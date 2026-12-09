using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildBundles
{
    [MenuItem("Assets/Build AssetBundles")]
    public static void Build()
    {
        var output = Path.GetFullPath("AssetBundles");
        Directory.CreateDirectory(output);
        var manifest = BuildPipeline.BuildAssetBundles(output,
            BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
        if (!manifest) throw new Exception("AssetBundle build failed. See the Unity Console.");
        Debug.Log("AssetBundles built at " + output);
    }
}
