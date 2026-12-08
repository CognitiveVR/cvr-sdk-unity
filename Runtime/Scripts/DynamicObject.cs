using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using UnityEngine;
using UnityEngine.XR;

//container for data and simple instance implementations (enable,disable) for dynamic object
//also includes fields for initialization
//this would also include some nice functions for beginning/ending engagements

//if this is using a dynamic object id pool, will grab a new id every time 'OnEnable' is called. if this is not needed, changing that function to 'Start' should be fine

namespace Cognitive3D
{
#if C3D_VIVEWAVE
    [DefaultExecutionOrder(+10)] //this must run after PoseTrackerManager on controllers is enabled
#endif
    [AddComponentMenu("Cognitive3D/Common/Dynamic Object")]
    [HelpURL("https://docs.cognitive3d.com/unity/dynamic-objects/")]
    [DisallowMultipleComponent]
    public class DynamicObject : MonoBehaviour
    {
        /// <summary>
        /// To know the "ID Source Type" set from inspector
        /// Must follow this order:
        ///     CustomID = 0
        ///     GeneratedID = 1
        ///     PoolID = 2
        /// </summary>
        public enum IdSourceType
        {
            CustomID = 0,
            GeneratedID = 1,
            PoolID = 2
        }

        // Default idSource
        public IdSourceType idSource = IdSourceType.CustomID;


#if UNITY_EDITOR
        //stores instanceid. used to check if something in editor has changed
        [System.NonSerialized]
        public int editorInstanceId;
        public bool HasCollider()
        {
            if (Cognitive3D_Preferences.Instance.DynamicObjectSearchInParent)
            {
                var collider = GetComponentInChildren<Collider>();
                if (collider == null)
                {
                    return false;
                }
                return true;
            }
            return true;
        }
#endif

        //data id is the general way to get the actual id from the dynamic object (generated or custom id). use GetId
        private string DataId;

        //custom id is set in editor and will be used when set. internal to be accessed by various editor windows
        /// <summary>
        /// should use GetId() to get the currently assigned dynamic object id
        /// </summary>
        [SerializeField]
        internal string CustomId;
        public float UpdateRate = 0.1f;
        internal string SyncId;
        internal string OwnerId;

        [Tooltip("Check for changes every N rendered frames instead of every Update Rate seconds. Gives consistent frame-to-frame spacing and keeps objects sharing an interval (e.g. a rig and the object it carries) sampling on the same frames.")]
        public bool RecordEveryNthFrame = false;

        [Tooltip("When 'Record Every Nth Frame' is on: check every N rendered frames. 1 = every frame, 2 = every 2nd frame, etc.")]
        public int FrameInterval = 2;

        //only used to indicate that the mesh needs to be exported/uploaded. false for controllers
        public bool UseCustomMesh
        {
            get { return !IsController; }
        }
        [SerializeField]
        internal string MeshName = string.Empty;

        public float PositionThreshold = 0.01f;
        public float RotationThreshold = 0.1f;
        public float ScaleThreshold = 0.1f;

        //used to select svg on SE to display button inputs
        public InputUtil.InputType inputType;
        public bool IsController;
        public bool IsRight;
        public bool IdentifyControllerAtRuntime = true;
        public InputUtil.ControllerType FallbackControllerType;
        private InputUtil.CommonDynamicMesh commonDynamicMesh;
        private InputUtil.ControllerDisplayType controllerDisplayType;

        public DynamicObjectIdPool IdPool;

        [System.NonSerialized]
        public Vector3 StartingScale;

        //make this dynamic object record position on the same frame as physics gaze
        public bool SyncWithPlayerGazeTick;
        private bool hasInitialized;

        #region Skeleton / Rig
        //When enabled, this dynamic object ALSO records its skeleton (bones) to the binary pose stream: a manifest
        //maps joint index -> glTF node name, and each block sends the root world transform plus every joint's local
        //pose (delta encoded, quantized, compressed). Reuses this object's id and MeshName.

        [Tooltip("Also record this object's skeleton (bones) to the binary pose stream, in addition to the dynamic transform.")]
        public bool TrackSkeleton = false;

        [Tooltip("Root bone of the skeleton. Defaults to this GameObject's transform.")]
        public Transform SkeletonRoot;

        [Tooltip("True for a skinned mesh rig (bones drive one mesh). False for a rigid rig whose parts are bone-parented MeshRenderers.")]
        public bool RiggedSkinMesh = true;

        //skeleton, built once on registration
        Transform[] rigJoints;             //all joint transforms in skeleton order; index 0 is the root

        string rigDataId;      //id used for the pose stream - same as this dynamic object's id
        bool rigRegistered;
        Serialization.PoseBlockRecorder poseRecorder; //binary pose-block stream
        int lastPoseTickFrame = -1; //pose stream samples once per real frame; SendData's flush loop re-enters OnUpdate and must not add samples
        #endregion

        private bool isNetworkedObject;

        void DelayEnable(InputDevice device, XRNode node, bool isValid)
        {
            GameplayReferences.OnControllerValidityChange -= DelayEnable;
            OnEnable();
        }

        void DelayEnableForNetwork(GameObject obj)
        {
            // Only process if this is the same GameObject
            if (obj != gameObject) return;

            MultiplayerUtil.OnNetworkObjectValid -= DelayEnableForNetwork;
            OnEnable();
        }

        private void OnEnable()
        {
            //skeleton/rig recording is driven centrally by the DynamicManager (registered in RegisterDynamicObject)
            if (TrackSkeleton && SkeletonRoot == null) { SkeletonRoot = transform; }

            //already initialized, skip
            if (hasInitialized) { return; }
            StartingScale = transform.lossyScale;
            string registerMeshName = MeshName;

            // Check if this is a networked object and if the network ID is not yet valid
            isNetworkedObject = MultiplayerUtil.IsNetworkedObject(gameObject);
            if (isNetworkedObject)
            {
                MultiplayerUtil.AddNetworkedDynamicObject(gameObject);
                if (!MultiplayerUtil.IsNetworkObjectValid(gameObject))
                {
                    // NetworkObject is not valid yet, delay registration
                    MultiplayerUtil.OnNetworkObjectValid += DelayEnableForNetwork;
                    return;
                }
            }

            IsController = inputType == InputUtil.InputType.Controller || inputType == InputUtil.InputType.Hand;

            // if a controller, delay registering the controller until the controller name has returned something valid
            // if current device is hands or null, then use fallback
            if (IsController)
            {
                GameplayReferences.SetController(this, IsRight);
                // Special case for hand tracking (particularly when session begins with hand): 
                //  need this because InputDevice.isValid returns false
                //  and InputDevice.name gives us nothing
                if (Cognitive3D_Manager.Instance?.GetComponent<Cognitive3D.Components.HandTracking>())
                {
                    // If starting with hands; use fallback controller which is hand
                    if (InputUtil.GetCurrentTrackedDevice() == InputUtil.InputType.Hand)
                    {
                        // just quickly look up controller by type, isRight
                        InputUtil.SetControllerFromFallback(FallbackControllerType, IsRight, out controllerDisplayType, out commonDynamicMesh);
                        registerMeshName = commonDynamicMesh.ToString();
                        RegisterDynamicObject(registerMeshName);
                        return;
                    }
                }

                if (IdentifyControllerAtRuntime)
                {
                    InputDevice device;
                    if (!GameplayReferences.GetControllerInfo(IsRight, out device))
                    {
                        GameplayReferences.OnControllerValidityChange += DelayEnable;
                        //register to some 'controller validity changed' event and try later
                        return;
                    }
                    else
                    {
                        controllerDisplayType = InputUtil.GetControllerPopupName(device.name, IsRight);
                        commonDynamicMesh = InputUtil.GetControllerMeshName(device.name, IsRight);
                        registerMeshName = commonDynamicMesh.ToString();

                        if (controllerDisplayType == InputUtil.ControllerDisplayType.unknown ||
                            commonDynamicMesh == InputUtil.CommonDynamicMesh.Unknown)
                        {
                            //failed to identify the controller - use the fallback
                            InputUtil.SetControllerFromFallback(FallbackControllerType, IsRight, out controllerDisplayType, out commonDynamicMesh);
                            registerMeshName = commonDynamicMesh.ToString();
                        }
                    }
                }
                else
                {
                    //just quickly look up controller by type, isRight
                    InputUtil.SetControllerFromFallback(FallbackControllerType, IsRight, out controllerDisplayType, out commonDynamicMesh);
                    registerMeshName = commonDynamicMesh.ToString();
                }
            }

            RegisterDynamicObject(registerMeshName);
        }
        
        private void RegisterDynamicObject(string registerMeshName)
        {
            //A rigged object's transform is carried by the rig stream (root p/r), so it does NOT self-record to the dynamic stream.
            bool skipDynamicTransform = TrackSkeleton;

            //temporary: controllers record faster than the 10 Hz default - frame-based (every N frames) or ~30 Hz time-based
            if (IsController && !skipDynamicTransform)
            {
                if (DynamicManager.ControllerFrameBased)
                {
                    RecordEveryNthFrame = true;
                    FrameInterval = DynamicManager.ControllerFrameInterval;
                }
                else
                {
                    UpdateRate = 1f / 30f;
                }
            }

            //gaze sync is just another recording clock; suppress it when the transform is driven elsewhere
            if (SyncWithPlayerGazeTick && !skipDynamicTransform)
            {
                UpdateRate = 64;
                PhysicsGaze.OnGazeTick += SyncWithGazeTick;
            }

            string registerid = (idSource == IdSourceType.CustomID) ? CustomId : "";

            if (idSource == IdSourceType.PoolID && IdPool != null)
            {
                CustomId = IdPool.GetId();
                registerid = CustomId;
            }

            if (isNetworkedObject)
            {
                if (MultiplayerUtil.IsPlayerAvatar(gameObject))
                {
                    OwnerId = MultiplayerUtil.GetOwnerId(gameObject);
                }
                else
                {
                    SyncId = MultiplayerUtil.GetNetworkId(gameObject);
                }
            }
            var Data = new DynamicData(gameObject.name, registerid, registerMeshName, transform, transform.position, transform.rotation, transform.lossyScale, PositionThreshold, RotationThreshold, ScaleThreshold, UpdateRate, IsController, inputType.ToString(), controllerDisplayType.ToString(), IsRight, SyncId, OwnerId);

            //rigged object: don't self-record transform snapshots to the dynamic stream - its transform lives in the rig stream.
            Data.SkipTransformRecording = skipDynamicTransform;

            //frame-count sampling for the transform (moot when the transform is externally driven)
            Data.UseFrameInterval = RecordEveryNthFrame && !SyncWithPlayerGazeTick && !skipDynamicTransform;
            Data.FrameInterval = Mathf.Max(1, FrameInterval);

            DataId = Data.Id;

            if (IsController)
            {
                Cognitive3D.DynamicManager.RegisterController(Data);
            }
            else
            {
                Cognitive3D.DynamicManager.RegisterDynamicObject(Data);
            }

            // Register UI DynamicObjects for gaze tracking without colliders
            var rectTransform = GetComponent<RectTransform>();
            if (rectTransform != null && PhysicsGaze.Instance != null)
            {
                var uiImage = GetComponent<UnityEngine.UI.Image>();
                if (uiImage != null)
                {
                    PhysicsGaze.RegisterUIDynamic(this, rectTransform, PhysicsGaze.Instance.uiImageDynamics, PhysicsGaze.Instance.uiImageRectTransforms);
                }

                var canvas = GetComponent<UnityEngine.Canvas>();
                if (canvas != null)
                {
                    PhysicsGaze.RegisterUIDynamic(this, rectTransform, PhysicsGaze.Instance.canvasDynamics, PhysicsGaze.Instance.canvasDynamicRectTransforms);
                }
            }

            hasInitialized = true;

            //now that the dynamic id exists, register the rig so the DynamicManager drives its skeleton recording
            if (TrackSkeleton)
            {
                //OnDisable marked the pose stream hidden (DisableAndFlush). Mark it visible again before the rig
                //re-baselines, so the next keyframe re-states enabled=true instead of carrying the old false forward.
                if (poseRecorder != null) { poseRecorder.SetEnabled(true); }
                DynamicManager.RegisterRig(this);
            }
        }

        //used by controller input tracker component to get the controller display type after initialize tries to identify it or fall back
        internal void GetControllerTypeData(out InputUtil.CommonDynamicMesh mesh, out InputUtil.ControllerDisplayType display)
        {
            //ensure that controller initial values have been set
            if (!hasInitialized)
            {
                OnEnable();
            }
            mesh = commonDynamicMesh;
            display = controllerDisplayType;
        }

        private void SyncWithGazeTick()
        {
            Cognitive3D.DynamicManager.RecordDynamic(DataId, false);
        }

        /// <summary>
        /// returns the Id of the Dynamic Object
        /// </summary>
        /// <returns></returns>
        public string GetId()
        {
            if (DynamicManager.IsDataActive(DataId))
                return DataId;
            if (!string.IsNullOrEmpty(CustomId))
                return CustomId;
            Util.logDebug("Dynamic Object ID " + DataId + " not found");
            return string.Empty;
        }

        /// <summary>
        /// sets the Id to a specific value. does not check for uniqueness. will unregister the previous id and re-register this id in this session
        /// intended only for in-app editor tooling
        /// </summary>
        /// <param name="customId"></param>
        public void SetCustomId(string customId)
        {
            //remove existing dynamic data from dynamic manager
            OnDisable();

            //update displayed customid
            this.idSource = IdSourceType.CustomID;
            this.CustomId = customId;

            //register new dynamic data with dynamic manager
            OnEnable();
        }

        /// <summary>
        /// sets the meshname to a specific value and re-registers the dynamic object data for this session
        /// intended only for in-app editor tooling
        /// </summary>
        /// <param name="meshName"></param>
        public void SetMeshName(string meshName)
        {
            //remove existing dynamic data from dynamic manager
            OnDisable();

            this.MeshName = meshName;

            //register new dynamic data with dynamic manager
            OnEnable();
        }

        /// <summary>
        /// sets the meshname and customid to a specific value and re-registers the dynamic object data for this session
        /// intended only for in-app editor tooling
        /// </summary>
        /// <param name="customId"></param>
        /// <param name="meshName"></param>
        public void SetCustomIdAndMeshName(string customId, string meshName)
        {
            //remove existing dynamic data from dynamic manager
            OnDisable();

            //update displayed customid
            this.idSource = IdSourceType.CustomID;
            this.CustomId = customId;
            this.MeshName = meshName;

            //register new dynamic data with dynamic manager
            OnEnable();
        }

        /// <summary>
        /// manually record position and rotation on this dynamic object
        /// </summary>
        public void RecordSnapshot()
        {
            DynamicManager.SetDirty(DataId);
        }

        /// <summary>
        /// manually record position and rotation and properties on this dynamic object
        /// </summary>
        public void RecordSnapshot(List<KeyValuePair<string, object>> properties)
        {
            DynamicManager.SetProperties(DataId, properties);
        }

        public void RecordSnapshot(Dictionary<string, object> properties)
        {
            List<KeyValuePair<string, object>> temp = new List<KeyValuePair<string, object>>(properties.Count);
            foreach (var prop in properties)
            {
                temp.Add(new KeyValuePair<string, object>(prop.Key, prop.Value));
            }
            DynamicManager.SetProperties(DataId, temp);
        }

        #region Engagement Events

        /// <summary>
        /// Alternate method for beginning a Custom Event and setting this Dynamic Object as the target
        /// </summary>
        /// <param name="engagementName">name of the event</param>
        public void BeginEngagement(string engagementName)
        {
            DynamicManager.BeginEngagement(GetId(), engagementName, GetId() + engagementName, null);
        }

        /// <summary>
        /// Alternate method for beginning a Custom Event and setting this Dynamic Object as the target
        /// </summary>
        /// <param name="engagementName"></param>
        /// <param name="uniqueEngagementId"></param>
        public void BeginEngagement(string engagementName, string uniqueEngagementId)
        {
            DynamicManager.BeginEngagement(GetId(), engagementName, uniqueEngagementId, null);
        }

        /// <summary>
        /// Alternate method for beginning a Custom Event and setting this Dynamic Object as the target
        /// </summary>
        /// <param name="engagementName"></param>
        /// <param name="uniqueEngagementId"></param>
        /// <param name="properties"></param>
        public void BeginEngagement(string engagementName, string uniqueEngagementId, List<KeyValuePair<string, object>> properties)
        {
            DynamicManager.BeginEngagement(GetId(), engagementName, uniqueEngagementId, properties);
        }

        /// <summary>
        /// Alternate method to end a Custom Event on a specific Dynamic Object. If the event does not exist, creates and immediately ends the event
        /// </summary>
        /// <param name="engagementName">the name of the Event to end</param>
        public void EndEngagement(string engagementName)
        {
            DynamicManager.EndEngagement(GetId(), engagementName, GetId() + engagementName, null);
        }

        /// <summary>
        /// Alternate method to end a Custom Event on a specific Dynamic Object. If the event does not exist, creates and immediately ends the event
        /// </summary>
        /// <param name="engagementName"></param>
        /// <param name="uniqueEngagementId"></param>
        public void EndEngagement(string engagementName, string uniqueEngagementId)
        {
            DynamicManager.EndEngagement(GetId(), engagementName, uniqueEngagementId, null);
        }

        /// <summary>
        /// Alternate method to end a Custom Event on a specific Dynamic Object. If the event does not exist, creates and immediately ends the event
        /// </summary>
        /// <param name="engagementName"></param>
        /// <param name="uniqueEngagementId"></param>
        /// <param name="properties"></param>
        public void EndEngagement(string engagementName, string uniqueEngagementId, List<KeyValuePair<string, object>> properties)
        {
            DynamicManager.EndEngagement(GetId(), engagementName, uniqueEngagementId, properties);
        }

        #endregion

        private void OnDisable()
        {
            //skeleton/rig teardown - mark disabled in the rig stream, then stop the manager from driving it
            if (TrackSkeleton)
            {
                if (poseRecorder != null) { poseRecorder.DisableAndFlush(rigJoints); } //mark hidden (enabled=false) + flush
                DynamicManager.RemoveRig(this);
                rigRegistered = false;
            }

            GameplayReferences.OnControllerValidityChange -= DelayEnable;
            MultiplayerUtil.OnNetworkObjectValid -= DelayEnableForNetwork;

            PhysicsGaze.OnGazeTick -= SyncWithGazeTick;

            // Unregister UI DynamicObjects from gaze tracking
            if (PhysicsGaze.Instance != null)
            {
                var uiImage = GetComponent<UnityEngine.UI.Image>();
                if (uiImage != null)
                {
                    PhysicsGaze.UnregisterUIDynamic(this, PhysicsGaze.Instance.uiImageDynamics, PhysicsGaze.Instance.uiImageRectTransforms);
                }
                var canvas = GetComponent<UnityEngine.Canvas>();
                if (canvas != null)
                {
                    PhysicsGaze.UnregisterUIDynamic(this, PhysicsGaze.Instance.canvasDynamics, PhysicsGaze.Instance.canvasDynamicRectTransforms);
                }
            }

            DynamicManager.SetTransform(DataId, transform);

            Cognitive3D.DynamicManager.RemoveDynamicObject(DataId);

            hasInitialized = false;
        }

        private void OnDestroy()
        {
            GameplayReferences.OnControllerValidityChange -= DelayEnable;
            MultiplayerUtil.OnNetworkObjectValid -= DelayEnableForNetwork;

            PhysicsGaze.OnGazeTick -= SyncWithGazeTick;

            // Unregister UI DynamicObjects from gaze tracking
            if (PhysicsGaze.Instance != null)
            {
                var uiImage = GetComponent<UnityEngine.UI.Image>();
                if (uiImage != null)
                {
                    PhysicsGaze.UnregisterUIDynamic(this, PhysicsGaze.Instance.uiImageDynamics, PhysicsGaze.Instance.uiImageRectTransforms);
                }
                var canvas = GetComponent<UnityEngine.Canvas>();
                if (canvas != null)
                {
                    PhysicsGaze.UnregisterUIDynamic(this, PhysicsGaze.Instance.canvasDynamics, PhysicsGaze.Instance.canvasDynamicRectTransforms);
                }
            }

            if (DynamicManager.IsDataActive(GetId()))
            {
                DynamicManager.SetTransform(DataId, transform);
                DynamicManager.RemoveDynamicObject(DataId);
            }
            hasInitialized = false;
        }

        #region Skeleton / Rig recording

        //Called by the DynamicManager on session begin / when registered mid-session: builds the skeleton (once)
        //and (re)starts the pose recorder so the next block sends a fresh manifest + baseline.
        internal void RigBuildAndManifest()
        {
            //NOTE: do NOT gate on Cognitive3D_Manager.IsInitialized here. DynamicManager.Initialize() (which runs this
            //for every registered rig on session begin) is called BEFORE the manager sets IsInitialized = true, so a
            //guard here would skip every rig that exists at session start - exactly like the dynamic-manifest loop
            //beside it, which is also unguarded. The RegisterRig (mid-session) path already checks IsInitialized.
            rigDataId = GetId();
            if (string.IsNullOrEmpty(rigDataId)) { rigDataId = string.IsNullOrEmpty(MeshName) ? gameObject.name : MeshName; }

            if (rigJoints == null) { RigBuildSkeleton(); }

            if (DynamicManager.CapturePoseStream && rigJoints != null && rigJoints.Length > 0)
            {
                if (poseRecorder == null)
                {
                    poseRecorder = new Serialization.PoseBlockRecorder(
                        rigJoints.Length, Serialization.PoseSteps.Default, DynamicManager.PoseStreamCodec, 5000000, OnPoseBlockReady); // 5 s blocks (or 2 MB dense, whichever first); bundled for upload by PoseUploadManager
                }
                poseRecorder.OnManifestSent();
            }

            rigRegistered = true;
        }

        //Flush the last partial pose block (called by the DynamicManager on session end / scene change).
        internal void FlushPoseStream()
        {
            if (poseRecorder != null) { poseRecorder.Flush(); }
        }

        //A finished pose block: upload it (with this object's manifest when the block starts a new baseline).
        void OnPoseBlockReady(Serialization.PoseBlockEncoder.Result block, bool resetBefore, uint seq)
        {
            Serialization.PosePayloadEnvelope.Manifest manifest = null;
            if (resetBefore && rigJoints != null)
            {
                var joints = new System.Collections.Generic.List<Serialization.PosePayloadEnvelope.Joint>(rigJoints.Length);
                for (int i = 0; i < rigJoints.Length; i++)
                {
                    joints.Add(new Serialization.PosePayloadEnvelope.Joint((uint)i, rigJoints[i] != null ? rigJoints[i].name : ""));
                }
                manifest = new Serialization.PosePayloadEnvelope.Manifest
                {
                    ManifestId = rigDataId,
                    Name = gameObject.name,
                    Mesh = MeshName,
                    FileType = "gltf",
                    RiggingMappingType = "jointID",
                    Root = "",
                    Joints = joints,
                    FirstSeq = seq,
                };
            }
            PoseUploadManager.Enqueue(rigDataId, block, resetBefore, seq, manifest);
        }

        //Called by the DynamicManager on scene change: re-send the manifest and re-baseline (consumer re-inits)
        internal void RigReManifest()
        {
            if (!rigRegistered) { return; }
            if (poseRecorder != null) { poseRecorder.OnManifestSent(); }
        }

        /// <summary>
        /// Returns the ordered bone/joint transforms for this rig (root first). Shared by the runtime recorder
        /// and the editor GLTF exporter so the manifest joint names line up with the exported skeleton nodes.
        /// </summary>
        public Transform[] GetBoneTransforms()
        {
            if (SkeletonRoot == null) { SkeletonRoot = transform; }

            var collected = new List<Transform>();

            //SKINNED rig: joints = the union of every SkinnedMeshRenderer's bone list, kept in smr.bones order.
            //Search from the DynamicObject (NOT SkeletonRoot) so this matches how the GLTF exporter finds the
            //skinned meshes - the skinned meshes are often siblings of the skeleton, not children of it. The
            //exporter writes skin.joints straight from smr.bones with no reordering, and Session Replay maps the
            //stream joint index to the glTF joint index positionally, so the order here must match smr.bones 1:1.
            SkinnedMeshRenderer[] skinnedMeshes = GetComponentsInChildren<SkinnedMeshRenderer>();

            foreach (var smr in skinnedMeshes)
            {
                if (smr == null || smr.bones == null || smr.bones.Length == 0) { continue; }
                //match the exporter: active meshes with geometry, owned by this dynamic (a nested DynamicObject exports its own skin)
                if (!smr.gameObject.activeInHierarchy || smr.sharedMesh == null) { continue; }
                if (smr.GetComponentInParent<DynamicObject>() != this) { continue; }
                for (int i = 0; i < smr.bones.Length; i++)
                {
                    Transform b = smr.bones[i];
                    if (b == null || collected.Contains(b)) { continue; }
                    collected.Add(b);
                }
            }

            if (collected.Count == 0)
            {
                //RIGID rig (no skinning): bones = transforms that don't carry renderable geometry
                collected.Add(SkeletonRoot);
                for (int i = 0; i < SkeletonRoot.childCount; i++)
                {
                    RigCollectBonesExcludingMeshes(SkeletonRoot.GetChild(i), collected);
                }
            }

            return collected.ToArray();
        }

        void RigBuildSkeleton()
        {
            //joint 0 is the skeleton root bone (skin.skeleton in the glTF); the pose stream sends its WORLD pose as
            //the block root and every other bone as a local pose, matching the exported skeleton node order 1:1.
            rigJoints = GetBoneTransforms();
        }

        //bones only: a transform with renderable geometry is a mesh part, not a bone (skipped, but still recursed).
        //subtrees the GLTF exporter leaves out are skipped entirely, since they can't be skin joints: inactive objects
        //and nested dynamics (they export and record on their own)
        void RigCollectBonesExcludingMeshes(Transform t, List<Transform> list)
        {
            if (!t.gameObject.activeInHierarchy) { return; }
            DynamicObject nested = t.GetComponent<DynamicObject>();
            if (nested != null && nested != this) { return; }
            bool isMeshObject = t.GetComponent<MeshRenderer>() != null
                || t.GetComponent<MeshFilter>() != null
                || t.GetComponent<SkinnedMeshRenderer>() != null;
            if (!isMeshObject) { list.Add(t); }
            for (int i = 0; i < t.childCount; i++)
            {
                RigCollectBonesExcludingMeshes(t.GetChild(i), list);
            }
        }

        //Driven by the DynamicManager each update: sample the pose block stream once per real frame.
        internal void RigTick()
        {
            if (!rigRegistered) { return; }

            //pose-block stream samples densely (once per real frame).
            //Guard against SendData's flush loop, which re-enters OnUpdate several times in one frame.
            if (poseRecorder != null && Time.frameCount != lastPoseTickFrame)
            {
                lastPoseTickFrame = Time.frameCount;
                poseRecorder.Tick(rigJoints);
            }
        }

        /// <summary>
        /// Marks the rig as tracked/untracked (e.g. call SetRigTracked(false) when hand tracking is lost). While
        /// untracked the pose stream records the object as hidden (enabled=false) instead of its pose.
        /// </summary>
        public void SetRigTracked(bool tracked)
        {
            if (poseRecorder != null) { poseRecorder.SetEnabled(tracked); }
        }

        #endregion

#if UNITY_EDITOR
        private void Reset()
    {
        //set name is not set otherwise
        if (string.IsNullOrEmpty(MeshName))
        {
            //CONSIDER meshfilter name + material name if one is found on this gameobject?
            MeshName = gameObject.name.ToLower().Replace(" ", "_").Replace("<", "_").Replace(">", "_").Replace("|", "_").Replace("?", "_").Replace("*", "_").Replace("\"", "_").Replace("/", "_").Replace("\\", "_").Replace(":", "_");
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        }

        //set custom id if not set otherwise
        if (string.IsNullOrEmpty(CustomId))
        {
            // This is used to create a consistent id from objects which are not in the scene
            // Instead of GUID we are using hash so the ids are always consistent given the object name
#if C3D_USE_DETERMINISTIC_DYNAMIC_ID
            System.Security.Cryptography.SHA256 mySha256 = System.Security.Cryptography.SHA256.Create();
            byte[] myStringInBytes = mySha256.ComputeHash(System.Text.Encoding.ASCII.GetBytes(MeshName));
            string s = "";
            for (int i = 0; i < myStringInBytes.Length; i++)
            {
                s += myStringInBytes[i].ToString("x2"); // "x2" means format the byte as hexadecimal
            }
            s = s.Substring(0, 31); // take the first 32 characters

            // format as abcdefgh-1234-5678-1234-abcdefghijkl
            s = s.Insert(8, "-");
            s = s.Insert(13, "-");
            s = s.Insert(18, "-");
            s = s.Insert(23, "-");
#else
            string s = System.Guid.NewGuid().ToString();
#endif
            CustomId = s;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        }
    }
#endif
    }
}