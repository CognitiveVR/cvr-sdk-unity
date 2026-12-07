using System.Collections;
using System.Collections.Generic;
using UnityEngine;

//instance data about how this specific dynamic thing should work
namespace Cognitive3D
{
    internal struct DynamicData
    {
        public string Name;
        public string MeshName;
        public Transform Transform;

        /// <summary>
        /// true if id is not empty and data should be updated
        /// </summary>
        public bool active;

        //true if customid was set on dynamicobject component. used to skip setting dynamicobjectid from shared list
        public bool UseCustomId;
        public string Id;
        public string SyncID;
        public string OwnerID;

        public Vector3 LastPosition;
        public Quaternion LastRotation;
        public Vector3 LastScale;
        public float PositionThreshold;
        public float RotationThreshold;
        public float ScaleThreshold;

        /// <summary>
        /// how often this dynamic should check for a changed position
        /// </summary>
        public float DesiredUpdateRate;
        /// <summary>
        /// the internally tracked time since last position change check
        /// </summary>
        public float UpdateInterval;

        /// <summary>
        /// if true, check for changes every FrameInterval rendered frames instead of every DesiredUpdateRate seconds.
        /// Gives consistent frame-to-frame cadence so multiple objects (e.g. a rig and a carried object) stay in sync.
        /// </summary>
        public bool UseFrameInterval;
        /// <summary>
        /// number of rendered frames between change checks when UseFrameInterval is true
        /// </summary>
        public int FrameInterval;
        /// <summary>
        /// internally tracked frames since last check (UseFrameInterval)
        /// </summary>
        public int FrameCounter;

        /// <summary>
        /// if true, this object does not self-record transform snapshots in the dynamic stream (its cadence is
        /// suppressed). Used for rigged objects (transform lives in the rig stream) and for synced followers
        /// (written only when their master drives them). Remove/enable handling still runs.
        /// </summary>
        public bool SkipTransformRecording;

        /// <summary>
        /// if the dynamic data should write the next time tick reaches it. if set externally, doesn't need to wait for update time
        /// </summary>
        public bool dirty;

        /// <summary>
        /// set to true when this object has done a snapshot with the 'enabled'=true property
        /// </summary>
        public bool hasEnabled;

        /// <summary>
        /// if true, sets various properties to false after tick
        /// </summary>
        public bool remove;

        /// <summary>
        /// true if any properties have been set. for faster checking than a null check
        /// </summary>
        public bool HasProperties;
        public List<KeyValuePair<string, object>> Properties;

        public string InputType;
        public bool IsController;
        public bool IsRightHand;
        public string ControllerType;

        public DynamicData(string name, string customid, string meshname, Transform transform, Vector3 position, Quaternion rotation, Vector3 scale, float posThreshold, float rotThreshold, float scaleThreshold, float updateInterval, bool iscontroller, string inputType, string controllerType, bool isRightHand, string syncId = "", string ownerId = "")
        {
            if (string.IsNullOrEmpty(customid))
            {
                string networkIdentity = !string.IsNullOrEmpty(ownerId) ? "owner:" + ownerId
                    : !string.IsNullOrEmpty(syncId) ? "sync:" + syncId
                    : string.Empty;
                Id = Cognitive3D.DynamicManager.GetUniqueObjectId(meshname, networkIdentity);
                UseCustomId = false;
            }
            else
            {
                Id = customid;
                UseCustomId = true;
            }

            SyncID = syncId;
            OwnerID = ownerId;
            Name = name;
            MeshName = meshname;
            Transform = transform;
            LastPosition = position;
            LastRotation = rotation;
            LastScale = scale;
            PositionThreshold = posThreshold;
            RotationThreshold = rotThreshold;
            ScaleThreshold = scaleThreshold;
            active = true;
            dirty = true;
            remove = false;
            hasEnabled = false;

            HasProperties = false;
            Properties = null;
            InputType = inputType;
            IsController = iscontroller;
            ControllerType = controllerType;
            IsRightHand = isRightHand;

            DesiredUpdateRate = updateInterval;
            UpdateInterval = 0;
            UseFrameInterval = false;
            FrameInterval = 1;
            FrameCounter = 0;
            SkipTransformRecording = false;
        }

        // Used for controllers/hands
        public DynamicData(string name, string customid, string meshname, Vector3 position, Quaternion rotation, float posThreshold, float rotThreshold, float updateInterval, string inputType, string controllerType, bool isRightHand)
        {
            if (string.IsNullOrEmpty(customid))
            {
                Id = Cognitive3D.DynamicManager.GetUniqueObjectId(meshname);
                UseCustomId = false;
            }
            else
            {
                Id = customid;
                UseCustomId = true;
            }

            SyncID = "";
            OwnerID = "";
            Name = name;
            MeshName = meshname;
            Transform = null; // Since this constructor doesn’t take a Transform
            LastPosition = position;
            LastRotation = rotation;
            LastScale = Vector3.zero;
            PositionThreshold = posThreshold;
            RotationThreshold = rotThreshold;
            ScaleThreshold = 0;
            active = true;
            dirty = true;
            remove = false;
            hasEnabled = false;

            HasProperties = false;
            Properties = null;
            InputType = inputType;
            IsController = true;
            ControllerType = controllerType;
            IsRightHand = isRightHand;

            DesiredUpdateRate = updateInterval;
            UpdateInterval = 0;
            UseFrameInterval = false;
            FrameInterval = 1;
            FrameCounter = 0;
            SkipTransformRecording = false;
        }
    }
}