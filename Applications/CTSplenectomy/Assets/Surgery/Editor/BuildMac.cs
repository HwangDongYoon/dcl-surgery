using System;
using System.IO;
using DCL.Surgery;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildMac
{
    public static void Build()
    {
        var args=Environment.GetCommandLineArgs();
        string output=ExistingMacBuildTarget.Resolve(args); // Validate explicit updates before any scene/settings writes.
        Build(output,BuildTarget.StandaloneOSX,args);
    }
    public static void BuildWindows()
    {
        if(Application.platform!=RuntimePlatform.WindowsEditor)throw new InvalidOperationException("Windows verification build requires the Windows Editor");
        var args=Environment.GetCommandLineArgs();int option=Array.IndexOf(args,"-surgeryWindowsTarget");
        if(option<0||option!=Array.LastIndexOf(args,"-surgeryWindowsTarget")||option>=args.Length-1||!Path.IsPathRooted(args[option+1]))throw new ArgumentException("One explicit absolute Windows target required");
        string output=Path.GetFullPath(args[option+1]),builds=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Builds"))+Path.DirectorySeparatorChar;
        if(!output.StartsWith(builds,StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetExtension(output),".exe",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Windows target must be an exe under this project's Builds directory");
        Build(output,BuildTarget.StandaloneWindows64,args);
    }
    static void Build(string output,BuildTarget target,string[] args)
    {
        Directory.CreateDirectory("Assets/Scenes");Directory.CreateDirectory("Assets/Resources/Materials");
        SutureStandard.Check(); // docs/ct-splenectomy/SUTURE_STANDARD.md: a build with other stitches stops here
        PatientVitals.Check(SurgeryProfile.Load()); // heart rate and pressure: a build whose numbers leave the published ones stops here
        SoundBank.Check(); // the computed sounds: none empty, too loud or clicking
        DclUrpSetup.Apply();
        foreach(string shader in new[]{"DCL/StandardLit","DCL/RoomSurface","DCL/PatientCutaway","DCL/OperativeSurface","Sprites/Default","DCL/CapsuleSurface","DCL/StillWater","DCL/SoftHorizonSky"})
        {string path="Assets/Resources/Materials/"+shader.Replace("/","_")+".mat";if(AssetDatabase.LoadAssetAtPath<Material>(path)==null)AssetDatabase.CreateAsset(new Material(Shader.Find(shader)),path);}
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var host=new GameObject("Surgery session");
        if(Array.IndexOf(args,"-surgerySourceLook")>=0||Array.IndexOf(args,"-surgerySourceFibreShadows")>=0||Array.IndexOf(args,"-surgerySourceLighting")>=0){var selected=host.AddComponent<SurgeryDisplayOptions>();selected.useSourceDisplay=Array.IndexOf(args,"-surgerySourceLook")>=0;selected.useSourceFibreShadows=Array.IndexOf(args,"-surgerySourceFibreShadows")>=0;selected.useSourceLighting=Array.IndexOf(args,"-surgerySourceLighting")>=0;}
        host.AddComponent<SurgerySession>();
        EditorSceneManager.SaveScene(scene,"Assets/Scenes/Surgery.unity");
        PlayerSettings.colorSpace=ColorSpace.Linear;
        PlayerSettings.productName="DCL CT Surgery";PlayerSettings.companyName="DCL";PlayerSettings.bundleVersion="0.12.0";
        PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Standalone,"org.dcl.ctsurgery");
        PlayerSettings.defaultScreenWidth=1600;PlayerSettings.defaultScreenHeight=1000;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;PlayerSettings.resizableWindow=true;PlayerSettings.runInBackground=true;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
        PlayerSettings.SetArchitecture(UnityEditor.Build.NamedBuildTarget.Standalone,1);
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        DerivedOrganBuildValidator.Prepare();
        try
        {
            if(target==BuildTarget.StandaloneOSX&&Array.IndexOf(args,ExistingMacBuildTarget.Option)>=0)ExistingMacBuildTarget.Validate(output);
            void Player(BuildOptions options)
            {
                var result=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{"Assets/Scenes/Surgery.unity"},locationPathName=output,target=target,options=options});
                if(result.summary.result!=BuildResult.Succeeded)throw new Exception("Build failed");
            }
            // A project whose build cache dates from a build without Burst code leaves the Burst step out for good, and every kernel then runs as slow
            // managed code (Mac builds from 2026-11 on). A build without the library is therefore made once more from an empty build cache.
            string burst=target==BuildTarget.StandaloneOSX?Path.Combine(output,"Contents/PlugIns/lib_burst_generated.bundle"):Path.Combine(Path.GetDirectoryName(output),Path.GetFileNameWithoutExtension(output)+"_Data/Plugins/x86_64/lib_burst_generated.dll");
            // DCL_DEMO=1 in the environment: a player for filming, without the "Development Build" mark. Its picture and test switches that need a debug build are off.
            var kind=Environment.GetEnvironmentVariable("DCL_DEMO")=="1"?BuildOptions.None:BuildOptions.Development;
            Player(kind);
            if(!File.Exists(burst)){Debug.Log("DCL_BUILD_BURST missing, build again from an empty cache: "+burst);Player(kind|BuildOptions.CleanBuildCache);}
            if(File.Exists(burst))Debug.Log("DCL_BUILD_BURST included");
            else if(target==BuildTarget.StandaloneOSX)throw new Exception("DCL_BUILD_BURST MISSING after a clean build: "+burst);
            else Debug.LogError("DCL_BUILD_BURST MISSING after a clean build, the kernels run as managed code: "+burst); // stops here too once a Windows build is known to have it
            Debug.Log("DCL_BUILD Succeeded "+output);
        }
        finally{DerivedOrganBuildValidator.Clear();}
    }
}
