// App Store rules for Doll Hunt, applied to every build:
// - iPhone only (iPads can still run it in iPhone mode, so the screens never look wrong)
// - only devices with ARKit can download it (Info.plist: UIRequiredDeviceCapabilities = arkit)
#if UNITY_IOS
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using System.IO;

public class DollStoreRules : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneOnly;
    }

    [PostProcessBuild(900)]
    public static void AddArkitRequirement(BuildTarget target, string path)
    {
        if (target != BuildTarget.iOS) return;
        string plistPath = Path.Combine(path, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        var root = plist.root;
        PlistElementArray caps = root["UIRequiredDeviceCapabilities"] as PlistElementArray;
        if (caps == null) caps = root.CreateArray("UIRequiredDeviceCapabilities");
        bool has = false;
        foreach (var v in caps.values)
            if (v is PlistElementString s && s.value == "arkit") has = true;
        if (!has) caps.AddString("arkit");
        plist.WriteToFile(plistPath);
    }
}
#endif
