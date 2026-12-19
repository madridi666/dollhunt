// Runs inside the Unity editor (and before every build):
// 1) Makes Assets/Resources/DollBase.mat (URP Lit) so the doll is never pink on the iPhone.
// 2) Puts the AR Occlusion Manager on the AR camera in the XR Origin prefab, so the camera
//    background writes real depth and furniture hides the doll (LiDAR devices).
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

[InitializeOnLoad]
public class DollSetup : IPreprocessBuildWithReport
{
    const string MatPath = "Assets/Resources/DollBase.mat";
    const string RigPath = "Assets/Samples/XR Interaction Toolkit/3.5.1/AR Starter Assets/Prefabs/XR Origin (AR Rig).prefab";

    public int callbackOrder => 1;
    static DollSetup() { EditorApplication.delayCall += Run; }
    public void OnPreprocessBuild(BuildReport report) { Run(); }

    public static void Run()
    {
        MakeMaterial();
        AddOcclusion();
        KeepGuiShaders();
    }

    // the rounded buttons use Unity's own rounded-box GUI shaders: make sure the iPhone build keeps them
    static void KeepGuiShaders()
    {
        var gs = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
        if (gs == null) return;
        var so = new SerializedObject(gs);
        var list = so.FindProperty("m_AlwaysIncludedShaders");
        if (list == null) return;
        bool changed = false;
        foreach (var name in new[] { "Hidden/Internal-GUIRoundedRect", "Hidden/Internal-GUIRoundedRectWithColorPerBorder", "Hidden/Internal-GUITextureClip", "Hidden/Internal-GUITexture" })
        {
            var sh = Shader.Find(name);
            if (sh == null) continue;
            bool has = false;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) { has = true; break; }
            if (has) continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
            changed = true;
        }
        if (changed) { so.ApplyModifiedProperties(); AssetDatabase.SaveAssets(); Debug.Log("DollSetup: GUI shaders kept for the build"); }
    }

    static void MakeMaterial()
    {
        if (AssetDatabase.LoadAssetAtPath<Material>(MatPath) != null) return;
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (sh == null) { Debug.LogWarning("DollSetup: no URP shader found"); return; }
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        AssetDatabase.CreateAsset(new Material(sh) { name = "DollBase" }, MatPath);
        AssetDatabase.SaveAssets();
        Debug.Log("DollSetup: created " + MatPath);
    }

    static void AddOcclusion()
    {
        string path = RigPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            var found = AssetDatabase.FindAssets("XR Origin (AR Rig) t:Prefab");
            if (found.Length == 0) { Debug.LogWarning("DollSetup: AR rig prefab not found"); return; }
            path = AssetDatabase.GUIDToAssetPath(found[0]);
        }
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var bg = root.GetComponentInChildren<ARCameraBackground>(true);
            if (bg == null) { Debug.LogWarning("DollSetup: no ARCameraBackground in rig"); return; }
            var occ = bg.GetComponent<AROcclusionManager>();
            bool changed = false;
            if (occ == null) { occ = bg.gameObject.AddComponent<AROcclusionManager>(); changed = true; }
            if (occ.requestedEnvironmentDepthMode != EnvironmentDepthMode.Best) { occ.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best; changed = true; }
            if (occ.requestedOcclusionPreferenceMode != OcclusionPreferenceMode.PreferEnvironmentOcclusion) { occ.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.PreferEnvironmentOcclusion; changed = true; }
            if (!occ.environmentDepthTemporalSmoothingRequested) { occ.environmentDepthTemporalSmoothingRequested = true; changed = true; }
            if (changed)
            {
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log("DollSetup: occlusion added to " + path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
}
