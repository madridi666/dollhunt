// Helpers for Unity Build Automation (cloud builds for iPhone).
// 1) PreExport: gives every cloud build a new build number (Apple refuses two uploads with the same number).
// 2) After an iOS build: tells Apple the game uses no special encryption, so TestFlight doesn't stop to ask.
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
using System.IO;
#endif

public static class CloudBuildHelpers
{
#if UNITY_CLOUD_BUILD
    public static void PreExport(UnityEngine.CloudBuild.BuildManifestObject manifest)
    {
        SetAppIcon();
        string number = manifest.GetValue<string>("buildNumber");
        if (!string.IsNullOrEmpty(number))
        {
            PlayerSettings.iOS.buildNumber = number;
            Debug.Log("Cloud build number set to " + number);
        }
    }
#endif

    // Apple requires a 1024x1024 app icon
    public static void SetAppIcon()
    {
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icon/AppIcon.png");
        if (icon == null) { Debug.LogWarning("App icon not found at Assets/Icon/AppIcon.png"); return; }
        PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
        Debug.Log("App icon set");
    }

    [PostProcessBuild(100)]
    public static void OnPostprocessBuild(BuildTarget target, string pathToBuiltProject)
    {
#if UNITY_IOS
        if (target != BuildTarget.iOS) return;
        string plistPath = Path.Combine(pathToBuiltProject, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        plist.root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
        plist.WriteToFile(plistPath);
#endif
    }
}
