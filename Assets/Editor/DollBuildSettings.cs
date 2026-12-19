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
        PlayerSettings.productName = "Doll Hunt";
        PlayerSettings.companyName = "Faisal Alshamsi";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.faisalalshamsi.dollhunt");
        PlayerSettings.iOS.cameraUsageDescription = "The camera is used to hide the doll in your home and find her.";
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
    }
}
