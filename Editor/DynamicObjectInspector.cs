using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;

namespace Cognitive3D
{
    [CustomEditor(typeof(Cognitive3D.DynamicObject))]
    [CanEditMultipleObjects]
    public class DynamicObjectInspector : Editor
    {
        public void OnEnable()
        {
            PrefabUtility.prefabInstanceUpdated += PrefabInstanceUpdated;
        }

        void PrefabInstanceUpdated(GameObject instance)
        {
            var dynamic = instance.GetComponent<DynamicObject>();
            if (dynamic == null) { return; }
            dynamic.editorInstanceId = 0;
            if (dynamic.editorInstanceId != Util.GetInstanceId(dynamic) || string.IsNullOrEmpty(dynamic.CustomId))
            {
                if (!string.IsNullOrEmpty(dynamic.CustomId))
                {
                    dynamic.editorInstanceId = Util.GetInstanceId(dynamic);
                    CheckCustomId();
                }
            }
        }

        public void OnDisable()
        {
            PrefabUtility.prefabInstanceUpdated -= PrefabInstanceUpdated;
        }

        /// <summary>
        /// Must follow this order:
        ///     CustomID = 0
        ///     GeneratedID = 1
        ///     PoolID = 2
        /// </summary>
        GUIContent[] idTypeNames = new GUIContent[] {
            new GUIContent("Custom Id", "For objects that start in the scene"),
            new GUIContent("Generate Id", "For spawned objects that DO NOT need aggregate data"),
            new GUIContent("Pool Id", "For spawned objects that need aggregate data")
        };

        static bool foldout = false;
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            
            bool basicGUIChanged = false;
            EditorGUI.BeginChangeCheck();

            //consider adding an actual property for id source - instead of infering from useCustomId and objectPool references. should simplify property display in inspector
            var script = serializedObject.FindProperty("m_Script");
            var updateRate = serializedObject.FindProperty("UpdateRate");
            var positionThreshold = serializedObject.FindProperty("PositionThreshold");
            var rotationThreshold = serializedObject.FindProperty("RotationThreshold");
            var scaleThreshold = serializedObject.FindProperty("ScaleThreshold");
            var customId = serializedObject.FindProperty("CustomId");
            var idSource = serializedObject.FindProperty("idSource");
            var meshname = serializedObject.FindProperty("MeshName");
            var isController = serializedObject.FindProperty("IsController");
            var syncWithGaze = serializedObject.FindProperty("SyncWithPlayerGazeTick");
            var idPool = serializedObject.FindProperty("IdPool");

            //skeleton / rig properties
            var trackSkeleton = serializedObject.FindProperty("TrackSkeleton");
            var skeletonRoot = serializedObject.FindProperty("SkeletonRoot");
            var riggedSkinMesh = serializedObject.FindProperty("RiggedSkinMesh");
            var recordEveryNthFrame = serializedObject.FindProperty("RecordEveryNthFrame");
            var frameInterval = serializedObject.FindProperty("FrameInterval");

            foreach (var t in serializedObject.targetObjects) //makes sure a custom id is valid
            {
                var dynamic = t as DynamicObject;
                if (dynamic.editorInstanceId != Util.GetInstanceId(dynamic) || string.IsNullOrEmpty(dynamic.CustomId)) //only check if something has changed on a dynamic, or if the id is empty
                {
                    if (dynamic.idSource == DynamicObject.IdSourceType.CustomID)
                    {
                        if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(dynamic.gameObject)))//scene asset
                        {
                            dynamic.editorInstanceId = Util.GetInstanceId(dynamic);
                            CheckCustomId();
                        }
                        else //project asset
                        {
                            dynamic.editorInstanceId = Util.GetInstanceId(dynamic);
                            if (string.IsNullOrEmpty(dynamic.CustomId))
                            {
                                string s = System.Guid.NewGuid().ToString();
                                dynamic.CustomId = s;
                            }
                        }
                    }
                }
            }

            //display script on component
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.PropertyField(script, true);
            EditorGUI.EndDisabledGroup();

            //use custom mesh and mesh text field
            if (targets.Length == 1)
            {
                var dyn = targets[0] as DynamicObject;
                if (!dyn.UseCustomMesh)
                {
                    EditorGUI.BeginDisabledGroup(true);
                    EditorGUILayout.TextField(new GUIContent("Mesh Name"), "Generated at Runtime");
                    EditorGUI.EndDisabledGroup();
                }
                else
                {
                    EditorGUILayout.PropertyField(meshname, new GUIContent("Mesh Name"));
                    dyn.MeshName = ValidateMeshName(dyn.MeshName);
                }
            }
            else
            {
                EditorGUILayout.PropertyField(meshname, new GUIContent("Mesh Name"));
                foreach (var t in targets)
                {
                    var dyn = t as DynamicObject;
                    dyn.MeshName = ValidateMeshName(dyn.MeshName);
                }
            }

            //dynamic id sources - custom id, generate at runtime, id pool asset
            var primaryDynamic = targets[0] as DynamicObject;

            // Support for multi-select
            int targetIdType = (int)primaryDynamic.idSource;
            bool allSelectedShareIdType = true;

            // check if all selected objects have the same id type
            // match each idSource with the targetIdType of the first guy
            foreach (var t in targets)
            {
                var tdyn = (DynamicObject)t;
                if (tdyn.idSource == DynamicObject.IdSourceType.CustomID) { if (targetIdType != 0) { allSelectedShareIdType = false; break; } }
                else if (tdyn.idSource == DynamicObject.IdSourceType.PoolID) { if (targetIdType != 2) { allSelectedShareIdType = false; break; } }
                else if (targetIdType != 1) { allSelectedShareIdType = false; break; }
            }

            //if all id sources from selected objects are the same, display shared property fields
            //otherwise display 'multiple values'
            if (!allSelectedShareIdType)
            {
                EditorGUILayout.LabelField("Id Source", "Multiple Values");
            }
            else
            {
                GUILayout.BeginHorizontal();
                idSource.enumValueIndex = EditorGUILayout.Popup(new GUIContent("Id Source"), (int)primaryDynamic.idSource, idTypeNames);
                if (primaryDynamic.idSource == DynamicObject.IdSourceType.CustomID) //custom id
                {
                    EditorGUILayout.PropertyField(customId, new GUIContent(""));
                    idPool.objectReferenceValue = null;
                }
                else if (primaryDynamic.idSource == DynamicObject.IdSourceType.GeneratedID) //generate id
                {
                    EditorGUI.BeginDisabledGroup(true);
                    EditorGUILayout.LabelField(new GUIContent("Id will be generated at runtime", "This object will not be included in aggregation metrics on the dashboard"));
                    EditorGUI.EndDisabledGroup();
                    customId.stringValue = string.Empty;
                    idPool.objectReferenceValue = null;
                }
                else if (primaryDynamic.idSource == DynamicObject.IdSourceType.PoolID) //id pool
                {
                    EditorGUILayout.ObjectField(idPool, new GUIContent("", "Provides a consistent list of Ids to be used at runtime. Allows aggregated data from objects spawned at runtime"));
                    customId.stringValue = string.Empty;
                }
                GUILayout.EndHorizontal();

                if (primaryDynamic.idSource == DynamicObject.IdSourceType.PoolID) //id pool
                {
                    var dyn = target as DynamicObject;
                    if (dyn.IdPool == null)
                    {
                        if (GUILayout.Button("New Dynamic Object Id Pool")) //this can overwrite an existing id pool with the same name. should this just find a pool?
                        {
                            string poolMeshName = dyn.MeshName;
                            string assetPath = "Assets/" + poolMeshName + " Id Pool.asset";

                            //check if asset exists
                            var foundPool = (DynamicObjectIdPool)AssetDatabase.LoadAssetAtPath(assetPath, typeof(DynamicObjectIdPool));
                            if (foundPool == null)
                            {
                                var pool = GenerateNewIDPoolAsset(assetPath, dyn);
                                idPool.objectReferenceValue = pool;
                            }
                            else
                            {
                                //popup - new pool asset, add to existing pool (if matching mesh name), cancel
                                int result = EditorUtility.DisplayDialogComplex("Found Id Pool", "An existing Id Pool with the same mesh name was found. Do you want to use this Id Pool instead?", "New Asset", "Cancel", "Use Existing");

                                if (result == 0)//new asset with unique name
                                {
                                    string finalAssetPath = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(assetPath);
                                    var pool = GenerateNewIDPoolAsset(finalAssetPath, dyn);
                                    idPool.objectReferenceValue = pool;
                                }
                                if (result == 2) //reference existing pool
                                {
                                    idPool.objectReferenceValue = foundPool;
                                }
                                if (result == 1) { }//cancel
                            }
                        }
                    }
                }
            }

            basicGUIChanged = EditorGUI.EndChangeCheck();


            foldout = EditorGUILayout.Foldout(foldout, "Advanced");
            bool advancedGUIChanged = false;
            EditorGUI.BeginChangeCheck();
            if (foldout)
            {
                //Export Button
                GUILayout.Label("Export and Upload", EditorStyles.boldLabel);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Export Mesh", "ButtonLeft", GUILayout.Height(30)))
                {
                    ExportUtility.ExportAllSelectedDynamicObjects();
                }

                //Thumbnail Button
                EditorGUI.BeginDisabledGroup(!EditorCore.HasDynamicExportFiles(meshname.stringValue));
                if (GUILayout.Button("Save Thumbnail\nfrom SceneView", "ButtonMid", GUILayout.Height(30)))
                {
                    foreach (var v in serializedObject.targetObjects)
                    {
                        EditorCore.SaveDynamicThumbnailSceneView((v as DynamicObject).gameObject);
                    }
                }
                EditorGUI.EndDisabledGroup();

                //Upload Button
                EditorGUI.BeginDisabledGroup(!EditorCore.HasDynamicExportFiles(meshname.stringValue));
                if (GUILayout.Button("Upload Mesh", "ButtonRight", GUILayout.Height(30)))
                {
                    List<GameObject> uploadList = new List<GameObject>(Selection.gameObjects);
                    System.Action uploadMeshesOnManifest = delegate
                    {
                        ExportUtility.UploadSelectedDynamicObjectMeshes(uploadList, true);
                    };
                    UploadCustomIdForAggregation(uploadMeshesOnManifest);
                }
                EditorGUI.EndDisabledGroup();

                //texture export settings
                GUILayout.EndHorizontal();
                GUIContent[] textureQualityNames = new GUIContent[] { new GUIContent("Full"), new GUIContent("Half"), new GUIContent("Quarter")/*, new GUIContent("Eighth"), new GUIContent("Sixteenth"), new GUIContent("Thirty Second"), new GUIContent("Sixty Fourth") */};
                int[] textureQualities = new int[] { 1, 2, 4/*, 8, 16, 32, 64*/ };
                Cognitive3D_Preferences.Instance.TextureResize = EditorGUILayout.IntPopup(new GUIContent("Texture Export Quality", "Reduce textures when uploading to scene explorer"), Cognitive3D_Preferences.Instance.TextureResize, textureQualityNames, textureQualities);
                GUILayout.Space(5);

                //Controller Settings
                if (targets.Length == 1)
                {
                    GUILayout.Label("Controller Settings", EditorStyles.boldLabel);
                    EditorGUI.indentLevel++;
                    var dyn = targets[0] as DynamicObject;
                    dyn.inputType = (InputUtil.InputType)EditorGUILayout.EnumPopup(new GUIContent("Input Type","Used if this controller cannot be identified at runtime"),dyn.inputType);
                    dyn.IsController = dyn.inputType == InputUtil.InputType.Controller || dyn.inputType == InputUtil.InputType.Hand;
                    EditorGUI.BeginDisabledGroup(dyn.inputType == InputUtil.InputType.None);
                    dyn.IsRight = EditorGUILayout.Toggle("Is Right Hand",dyn.IsRight);
                    dyn.IdentifyControllerAtRuntime = EditorGUILayout.Toggle(new GUIContent("Identify Controller at Runtime","Use Unity's API to try to identify the InputDevice name"), dyn.IdentifyControllerAtRuntime);
                    dyn.FallbackControllerType = (InputUtil.ControllerType)EditorGUILayout.EnumPopup(new GUIContent("Fallback Controller Type","Used if this controller cannot be identified at runtime"),dyn.FallbackControllerType);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel--;
                }

                //Snapshot Threshold
                GUILayout.Label("Data Snapshot", EditorStyles.boldLabel);
                EditorGUI.indentLevel++;

                EditorGUILayout.PropertyField(syncWithGaze, new GUIContent("Sync with Gaze", "Records the transform of the Dynamic Object on the same frame as gaze. This will smooth the movement of this object in SceneExplorer relative to the player"));

                EditorGUI.BeginDisabledGroup(syncWithGaze.boolValue);
                EditorGUILayout.PropertyField(recordEveryNthFrame, new GUIContent("Record Every Nth Frame", "Check for changes every N rendered frames instead of every Update Rate seconds. Consistent frame-to-frame cadence that keeps related objects (e.g. a rig and the object it carries) sampling on the same frames"));
                if (recordEveryNthFrame.boolValue)
                {
                    EditorGUILayout.PropertyField(frameInterval, new GUIContent("Frame Interval", "Check every N rendered frames. 1 = every frame, 2 = every 2nd frame, etc."));
                    frameInterval.intValue = Mathf.Max(1, frameInterval.intValue);
                }
                EditorGUI.EndDisabledGroup();

                EditorGUI.BeginDisabledGroup(syncWithGaze.boolValue || recordEveryNthFrame.boolValue);
                EditorGUILayout.PropertyField(updateRate, new GUIContent("Update Rate", "Time interval (seconds) to check if this Dynamic Object has moved. Ignored when 'Record Every Nth Frame' is on"), GUILayout.MinWidth(50));
                EditorGUI.EndDisabledGroup();

                EditorGUILayout.PropertyField(positionThreshold, new GUIContent("Position Threshold", "Meters the object must move to write a new snapshot"));
                positionThreshold.floatValue = Mathf.Max(0, positionThreshold.floatValue);

                EditorGUILayout.PropertyField(rotationThreshold, new GUIContent("Rotation Threshold", "Degrees the object must rotate to write a new snapshot"));
                rotationThreshold.floatValue = Mathf.Max(0, rotationThreshold.floatValue);

                EditorGUILayout.PropertyField(scaleThreshold, new GUIContent("Scale Threshold", "Scale multiplier that must be exceeded to write a new snapshot"));
                scaleThreshold.floatValue = Mathf.Max(0, scaleThreshold.floatValue);
                EditorGUI.EndDisabledGroup();
                EditorGUI.indentLevel--;

                //Skeleton / Rig
                GUILayout.Space(5);
                GUILayout.Label("Skeleton / Rig", EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(trackSkeleton, new GUIContent("Track Skeleton", "Also record this object's skeleton (per-joint bone poses) to the binary pose stream, in addition to the dynamic transform"));
                if (trackSkeleton.boolValue)
                {
                    EditorGUILayout.PropertyField(skeletonRoot, new GUIContent("Skeleton Root", "Root bone of the skeleton. Defaults to this GameObject's transform"));
                    EditorGUILayout.PropertyField(riggedSkinMesh, new GUIContent("Rigged Skin Mesh", "On for a skinned mesh rig; off for a rigid rig whose parts are bone-parented MeshRenderers"));
                }
                EditorGUI.indentLevel--;
            } //advanced foldout

            advancedGUIChanged = EditorGUI.EndChangeCheck();

            if (basicGUIChanged || advancedGUIChanged)
            {
                foreach (var t in targets)
                {
                    var dyn = t as DynamicObject;
                    if (dyn.UseCustomMesh)
                    {
                        dyn.MeshName = ValidateMeshName(dyn.MeshName);
                    }
                }
                if (!Application.isPlaying)
                {
                    foreach (var t in targets)
                    {
                        EditorUtility.SetDirty(t);
                    }
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        void UploadCustomIdForAggregation(System.Action callback)
        {
            var dyn = target as DynamicObject;

            if (dyn.idSource == DynamicObject.IdSourceType.GeneratedID)
            {
                callback?.Invoke();
                return;
            }

            if (dyn.idSource == DynamicObject.IdSourceType.CustomID)
            {
                Debug.Log("Cognitive3D Dynamic Object: upload custom id to scene");
                UploadManifestWithIds(dyn, new[] { dyn.CustomId }, callback);
            }
            else if (dyn.IdPool != null)
            {
                Debug.Log("Cognitive3D Dynamic Object: Upload id pool to scene");
                UploadManifestWithIds(dyn, dyn.IdPool.Ids, callback);
            }
            else
            {
                callback?.Invoke();
            }
        }

        void UploadManifestWithIds(DynamicObject dyn, string[] ids, System.Action callback)
        {
            EditorCore.RefreshSceneVersion(() =>
            {
                var manifest = new AggregationManifest();
                foreach (var id in ids)
                {
                    var entry = CreateManifestEntry(dyn, id);
                    manifest.objects.Add(entry);
                }
                EditorCore.UploadManifest(manifest, callback);
            });
        }

        AggregationManifest.AggregationManifestEntry CreateManifestEntry(DynamicObject dyn, string id)
        {
            var transform = dyn.transform;
            var scale = new float[] { transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z };
            var position = new float[] { transform.position.x, transform.position.y, transform.position.z };
            var rotation = new float[] { transform.rotation.x, transform.rotation.y, transform.rotation.z, transform.rotation.w };

            return new AggregationManifest.AggregationManifestEntry(
                dyn.gameObject.name,
                dyn.MeshName,
                id,
                dyn.IsController,
                scale,
                position,
                rotation
            );
        }

        void CheckCustomId()
        {
            if (Application.isPlaying) { return; }
            HashSet<string> usedids = new HashSet<string>();

            //check against all dynamic object id pool contents
            var pools = EditorCore.GetDynamicObjectPoolAssets;

            foreach(var pool in pools)
            {
                if (pool.Ids == null || pool.Ids.Length == 0)
                {
                    continue;
                }
                foreach(var id in pool.Ids)
                {
                    usedids.Add(id);
                }
            }
            
            var dynamics = Util.FindObjects<DynamicObject>();

            for (int i = dynamics.Length - 1; i >= 0; i--) //loop backwards to adjust newest dynamics instead of oldest
            {
                if (dynamics[i].idSource != DynamicObject.IdSourceType.CustomID) { continue; }

                if (usedids.Contains(dynamics[i].CustomId) || string.IsNullOrEmpty(dynamics[i].CustomId))
                {
                    string guid = System.Guid.NewGuid().ToString();
                    dynamics[i].CustomId = guid;
                    usedids.Add(guid);
                    Util.logDebug(dynamics[i].gameObject.name + " has same customid, set new guid " + guid);
                    if (!Application.isPlaying)
                    {
                        UnityEditor.EditorUtility.SetDirty(dynamics[i]);
                        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
                    }
                }
                else
                {
                    usedids.Add(dynamics[i].CustomId);
                }
            }
        }

        string ValidateMeshName(string input)
        {
            //TODO replace non-ascii characters
            string inputMod = input.Replace(" ", "_").Replace("<", "_").Replace(">", "_").Replace("|", "_").Replace("?", "_").Replace("*", "_").Replace("\"", "_").Replace("/", "_").Replace("\\", "_").Replace(":", "_").Replace("#", "_").Replace("[", "_").Replace("]", "_").Replace("%", "_").Replace("^", "_").Replace("$", "_");
            return inputMod;
        }

        DynamicObjectIdPool GenerateNewIDPoolAsset(string assetPath, DynamicObject dynamic)
        {
            var pool = ScriptableObject.CreateInstance<DynamicObjectIdPool>();
            pool.Ids = new string[1] { System.Guid.NewGuid().ToString() };
            pool.MeshName = dynamic.MeshName;
            pool.PrefabName = dynamic.gameObject.name;
            AssetDatabase.CreateAsset(pool, assetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return pool;
        }
    }
}
 