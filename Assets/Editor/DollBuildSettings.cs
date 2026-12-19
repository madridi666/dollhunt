// iPhone settings for "وين الدمية؟": camera permission text, portrait screen, AR required.
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

[InitializeOnLoad]
public class DollBuildSettings : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    static DollBuildSettings() { EditorApplication.delayCall += Apply; }

    public void OnPreprocessBuild(BuildReport report) { Apply(); }

    public static void Apply()
    {
        PlayerSettings.productName = "وين الدمية";
        PlayerSettings.companyName = "Faisal Alshamsi";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.faisalalshamsi.dollhunt");
        PlayerSettings.iOS.cameraUsageDescription = "اللعبة تستخدم الكاميرا عشان تخبي الدمية وتدور عليها في البيت";
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.iOS.requiresARKitSupport = true;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
    }
}
