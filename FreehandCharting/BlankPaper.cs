using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FreehandCharting
{
    internal sealed class PaperDisplay : MonoBehaviour
    {
        internal const int Ocean = 115;
        private static readonly System.Reflection.MethodInfo fold = AccessTools.Method(typeof(ShipItemFoldable), "Fold");
        private static readonly System.Reflection.FieldInfo openSize = AccessTools.Field(typeof(ShipItemFoldable), "unfoldedColSize");

        // Like vanilla shop spawners, each display is a direct child of island scenery.
        // The layout is expressed entirely in that parent's local coordinates.
        internal static void SceneLoaded(Scene scene, LoadSceneMode mode) => AddStock(scene);

        // A scenery scene can be present before the game's prefab directory starts.
        [HarmonyPatch(typeof(PrefabsDirectory), "Start")]
        private static class DirectoryReady
        {
            private static void Postfix()
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                    AddStock(SceneManager.GetSceneAt(i));
            }
        }

        private static void AddStock(Scene scene)
        {
            if (!scene.isLoaded || !PrefabsDirectory.instance || fold == null || openSize == null) return;
            var prefabs = PrefabsDirectory.instance.directory;
            if (prefabs == null || prefabs.Length <= Ocean || !prefabs[Ocean]) return;
            var source = prefabs[Ocean].GetComponent<ShipItemFoldable>();
            if (!source || !source.foldedMesh) return;

            foreach (var root in scene.GetRootGameObjects())
            {
                PaperLayout pose;
                if (!PaperLayout.TryGet(root.name, out pose)) continue;
                if (root.GetComponentInChildren<PaperDisplay>(true)) return;
                var stock = new GameObject("Blank Paper display");
                stock.transform.SetParent(root.transform, false);
                stock.transform.localPosition = pose.Position;
                stock.transform.localRotation = pose.Rotation;
                stock.transform.localScale = Vector3.one * pose.Scale;
                stock.AddComponent<PaperDisplay>();
                // Vanilla ShopItemSpawner.Start disables its placeholder renderer.
                stock.AddComponent<MeshRenderer>().enabled = false;
                var spawner = stock.AddComponent<ShopItemSpawner>();
                spawner.itemPrefab = prefabs[Ocean];
                spawner.availableAtNight = false;
                spawner.priceMult = 1f;
                return;
            }
        }

        [HarmonyPatch(typeof(ShopItemSpawner), "SpawnItem")]
        private static class StockMaps
        {
            private static void Postfix(ShopItemSpawner __instance)
            {
                if (!__instance.GetComponent<PaperDisplay>()) return;
                var item = __instance.GetComponentInChildren<ShipItemFoldable>(true);
                if (!item) return;
                ShowRoll(item, __instance);
            }
        }

        internal static void ShowRoll(ShipItemFoldable item, ShopItemSpawner spawner)
        {
            BlankPaper.Apply(item);
            item.transform.localScale = Vector3.one;
            // OnLoad can run after stocking. Its collider is already folded by then.
            // Retain the full prefab width and keep the first use an unfold action.
            openSize.SetValue(item, spawner.itemPrefab.GetComponent<BoxCollider>().size);
            fold.Invoke(item, null);
        }
    }

    internal static class BlankPaper
    {
        private static string Key(int id) => FreehandCharting.Id + ".paper." + id;

        internal static void Apply(ShipItemFoldable item)
        {
            // The ocean print, chart collider and ink quad share the same XY bounds.
            // Override only this sheet's print, keeping its vanilla folding and lighting.
            var face = item.transform.Find("Quad");
            var print = face ? face.GetComponent<Renderer>() : null;
            if (!print) return;
            var properties = new MaterialPropertyBlock();
            print.GetPropertyBlock(properties);
            properties.SetTexture("_MainTex", ChartAssets.Paper);
            properties.SetVector("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f));
            print.SetPropertyBlock(properties);
            print.enabled = true;
            item.name = "Blank Paper";
            item.value = 400;
        }

        [HarmonyPatch(typeof(ShipItem), "Sell")]
        private static class Purchase
        {
            private static void Prefix(ShipItem __instance, out PaperDisplay __state)
            {
                __state = __instance is ShipItemFoldable && __instance.transform.parent ?
                    __instance.transform.parent.GetComponent<PaperDisplay>() : null;
            }

            private static void Postfix(ShipItem __instance, PaperDisplay __state)
            {
                if (!__state) return;
                if (__instance.sold)
                {
                    var owner = __instance.GetComponent<SaveablePrefab>();
                    if (owner && owner.instanceId != 0 && GameState.modData != null)
                        GameState.modData[Key(owner.instanceId)] = "1";
                }
            }
        }

        // ShipItem calls OnLoad after modData has been assigned, including for
        // maps restored later from a boat or inventory.
        [HarmonyPatch(typeof(ShipItemFoldable), "OnLoad")]
        private static class Restore
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ShipItemFoldable __instance)
            {
                var parent = __instance.transform.parent;
                if (parent && parent.GetComponent<PaperDisplay>())
                {
                    PaperDisplay.ShowRoll(__instance, parent.GetComponent<ShopItemSpawner>());
                    return;
                }
                var owner = __instance.GetComponent<SaveablePrefab>();
                if (owner && owner.prefabIndex == PaperDisplay.Ocean && owner.instanceId != 0 &&
                    GameState.modData != null && GameState.modData.ContainsKey(Key(owner.instanceId)))
                {
                    Apply(__instance);
                    if (__instance.GetComponent<MeshFilter>().sharedMesh == __instance.foldedMesh)
                        __instance.amount = 1f;
                }
            }
        }
    }
}

