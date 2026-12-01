using System;
using System.IO;
using FarmCuisine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed class CropImport : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if(!assetPath.StartsWith("Assets/Resources/Cozy/") && !assetPath.StartsWith("Assets/Resources/Crop07/") && !assetPath.StartsWith("Assets/Resources/Crop08/"))return;
        var texture=(TextureImporter)assetImporter;
        texture.textureType=TextureImporterType.Default;
        texture.filterMode=FilterMode.Point;
        texture.mipmapEnabled=false;
        texture.textureCompression=TextureImporterCompression.Uncompressed;
        texture.alphaIsTransparency=true;
        texture.wrapMode=TextureWrapMode.Clamp;
        texture.npotScale=TextureImporterNPOTScale.None;
        texture.maxTextureSize=4096;
    }
}

public static class PreproductionBuild
{
    [MenuItem("Honeybrook/Build Crop Defense 10")]
    public static void Build()
    {
        var rules=JsonUtility.FromJson<CropRules>(File.ReadAllText("Assets/Resources/Crop07/Rules.json"));
        if(rules.crops.Length!=4 || rules.waves.Length!=6 || rules.enemies.Length!=5 ||
           rules.crops.Length*3!=12)throw new Exception("Invalid gameplay catalog");
        if(!File.Exists("Assets/Resources/Crop07/Crop.png") || !File.Exists("Assets/Resources/Crop07/Units.png"))
            throw new Exception("Crop atlas missing");
        const string folder="Assets/CropScenes", path=folder+"/Honeybrook.unity";
        Directory.CreateDirectory(folder);AssetDatabase.Refresh();
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var stage=new GameObject("Honeybrook").AddComponent<CropStage>();
        stage.spriteMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/Settings/Sprite-Unlit-Default.mat");
        stage.gameObject.AddComponent<CropCapture>();
        if(!EditorSceneManager.SaveScene(scene,path))throw new Exception("Scene save failed");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(path,true)};
        PlayerSettings.productName="Farm Cuisine Defense Crop Defense 10";
        PlayerSettings.defaultScreenWidth=1920;
        PlayerSettings.defaultScreenHeight=1080;
        PlayerSettings.runInBackground=true;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory("Build/Release");
        var report=BuildPipeline.BuildPlayer(new[]{path},"Build/Release/Honeybrook.exe",BuildTarget.StandaloneWindows64,BuildOptions.None);
        if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new Exception("Windows build failed");
        Debug.Log($"CROP10_BUILD_PASS {report.summary.totalSize}");
    }
}
