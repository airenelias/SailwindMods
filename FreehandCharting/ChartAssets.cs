using System.IO;
using System.Linq;
using UnityEngine;

namespace FreehandCharting
{
    internal static class ChartAssets
    {
        private static AssetBundle bundle;
        internal static Mesh Pen, Draped, Cloth;
        internal static Texture2D Paper;
        internal static Material PenFinish, ClothFinish;

        private static T Get<T>(string name) where T : Object
        {
            var asset = bundle.LoadAsset<T>(name);
            if (!asset) throw new InvalidDataException("Missing " + name + " in FreehandCharting.assets");
            return asset;
        }

        private static Mesh MeshFrom(string model, string name)
        {
            var mesh = bundle.LoadAssetWithSubAssets<Mesh>(model).SingleOrDefault(x => x.name == name);
            if (!mesh) throw new InvalidDataException("Missing mesh " + name + " in " + model);
            return mesh;
        }

        private static Material MaterialFrom(string model, string meshName)
        {
            var filter = Get<GameObject>(model).GetComponentsInChildren<MeshFilter>(true)
                .SingleOrDefault(x => x.sharedMesh && x.sharedMesh.name == meshName);
            var renderer = filter ? filter.GetComponent<Renderer>() : null;
            var material = renderer ? renderer.sharedMaterial : null;
            if (!material || !material.mainTexture)
                throw new InvalidDataException("Missing textured material for " + meshName + " in " + model);
            return material;
        }

        internal static void Load(string dllPath)
        {
            string path = Path.Combine(Path.GetDirectoryName(dllPath), "FreehandCharting.assets");
            if (!File.Exists(path)) throw new FileNotFoundException("Missing asset bundle at " + path);
            bundle = AssetBundle.LoadFromFile(path);
            if (!bundle) throw new InvalidDataException("Cannot load " + path);
            Pen = MeshFrom("LetteringPen.fbx", "pen");
            Draped = MeshFrom("InkCloth.fbx", "cloth_draped");
            Cloth = MeshFrom("InkCloth.fbx", "cloth_held");
            PenFinish = MaterialFrom("LetteringPen.fbx", "pen");
            ClothFinish = MaterialFrom("InkCloth.fbx", "cloth_held");
            Paper = Get<Texture2D>("Paper.png");
            ChartText.Load(Get<Font>("Mayonice.ttf"));
        }

        internal static void Release()
        {
            ChartText.Release();
            Pen = Draped = Cloth = null;
            Paper = null;
            PenFinish = ClothFinish = null;
            if (bundle) bundle.Unload(true);
            bundle = null;
        }
    }
}

