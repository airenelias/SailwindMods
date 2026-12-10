using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace FreehandCharting
{
    [BepInPlugin(Id, PluginName, Version)]
    public sealed partial class FreehandCharting : BaseUnityPlugin
    {
        private static FreehandCharting plugin;
        internal static void Warn(string message) => plugin.Logger.LogWarning(message);
        private static readonly FieldInfo drawingLine = AccessTools.Field(typeof(MapChart), "drawingLine");
        private static readonly FieldInfo currentLine = AccessTools.Field(typeof(MapChart), "currentLine");
        private static bool CanCancelRuler => drawingLine?.FieldType == typeof(bool) && currentLine?.FieldType == typeof(ChartLine);
        private Harmony patches;
        private Action releasePauseClaim;
        private MapChart chart;
        private Collider paper;
        private ChartProjection projection;
        private float labelPixels;
        private bool canPlaceLabel;
        private bool tracing, naming;
        private int guardFrame = -1;
        private int ink;
        private ChartMark draft;
        private PenProfile strokePen;
        private float previewDiameter;
        private Vector2 previewTip;
        private Color previewColor;
        private ConfigEntry<float> startPixels, endPixels, taperPixels, fontPixels, smoothingMs;
        private float NibPixels => startPixels.Value;
        private bool held, dispatchClick, hasInkSurface;
        private static bool Routing => MapPan.Available && plugin && plugin.hasInkSurface && plugin.state && plugin.state.CanSave;
        private static int escapeFrame = -1;
        private bool erasing, quickErase;
        private ToolTray tray;
        private ChartTool selectedTool;
        private Vector2 lastErase;
        private string label = "", status = "";
        private Vector2 anchor, across, up;
        private readonly List<Vector2> points = new List<Vector2>();
        private Vector2 penDownScreen;
        private readonly List<Vector2> smoothed = new List<Vector2>();
        private readonly StrokeSmoother strokeSmoother = new StrokeSmoother();
        private int smoothedSamples;
        private bool eraseOnPaper;
        private PageState state;
        private int caretIndex;

        private ConfigEntry<float> Setting(string section, string key, float value, float min, float max, string description)
        {
            return Config.Bind(section, key, value, new ConfigDescription(description, new AcceptableValueRange<float>(min, max)));
        }

        private void ConfigurePen()
        {
            bool saveOnChange = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            try
            {
                smoothingMs = Setting("Freehand", "SmoothingWindowMilliseconds", 100f, 0f, 1000f,
                    "Time to catch a stationary quill, in milliseconds. Steady movement trails by half this time. 0 follows the quill directly.");
                startPixels = Setting("Pen", "StartThicknessPixels", 3f, .1f, 64f, "Starting diameter of new strokes and ruler lines, in screen pixels at pen-down.");
                endPixels = Setting("Pen", "EndThicknessPixels", 1.75f, 0f, 64f, "Final diameter in screen pixels at pen-down. Use equal widths for uniform ink, or 0 for a pointed end.");
                taperPixels = Setting("Freehand", "TaperDistancePixels", 200f, 1f, 10000f, "Stroke length to reach the final diameter, in screen pixels at pen-down.");
                fontPixels = Setting("Labels", "DefaultFontSizePixels", 30f, 4f, 256f, "New label font size in screen pixels while placing it. Zoom in to fit smaller writing on the paper.");
            }
            finally { Config.SaveOnConfigSet = saveOnChange; }
            Config.Save();
        }

        private PenProfile Profile(float width, float taper) =>
            new PenProfile(width, endPixels.Value / NibPixels, taper / NibPixels * width * ChartRenderer.BroadNib);

        private void Awake()
        {
            ConfigurePen();
            try { ChartAssets.Load(Info.Location); }
            catch (Exception e)
            {
                Logger.LogError("Freehand Charting disabled. Install the matching FreehandCharting.assets beside the DLL. " + e);
                ChartAssets.Release();
                enabled = false;
                return;
            }
            plugin = this;
            if (!CanCancelRuler) Warn("Ruler internals changed. Native ruler cancellation will be used.");
            patches = new Harmony(Id);
            patches.PatchAll(typeof(FreehandCharting).Assembly);
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += PaperDisplay.SceneLoaded;
            Logger.LogInfo("Freehand Charting ready");
        }

        // Register after every plugin has completed Awake, without imposing a load dependency.
        private void Start()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("com.diamondminer99.playermodel", out var model)
                || !model.Instance) return;
            var api = model.Instance.GetType().Assembly.GetType("SailwindPlayerModel.PauseMenuPatches");
            var field = api?.GetField("ExtraPauseKeyClaim", BindingFlags.Public | BindingFlags.Static);
            if (field == null || field.FieldType != typeof(Func<bool>))
            {
                Warn("PlayerModel's public pause-key callback is unavailable.");
                return;
            }
            var previous = (Func<bool>)field.GetValue(null);
            // HarmonyX runs later prefixes even when the vanilla handler is skipped.
            Func<bool> claim = () => escapeFrame == Time.frameCount || previous?.Invoke() == true;
            field.SetValue(null, claim);
            releasePauseClaim = () =>
            {
                if (Equals(field.GetValue(null), claim)) field.SetValue(null, previous);
            };
        }


        private void OnDestroy()
        {
            releasePauseClaim?.Invoke();
            if (naming) CloseName();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= PaperDisplay.SceneLoaded;
            if (patches != null) patches.UnpatchSelf();
            ChartRenderer.EndPreview(false);
            ChartRenderer.Clear();
            EraserDrag.Release();
            if (tray) Destroy(tray);
            ChartAssets.Release();
            plugin = null;
        }

        private static bool Editing => plugin && (plugin.naming || Time.frameCount <= plugin.guardFrame);

        [HarmonyPatch(typeof(MapTableCamera), "LookRaycast")]
        private static class IgnoreKitPointer
        {
            // Avoid briefly revealing the hardware cursor before LateUpdate hides it.
            // Rulers and other menus retain the native cursor behavior.
            private static void SetCursorVisible(bool visible) =>
                Cursor.visible = visible && !(Routing && plugin.chart && QuillSelected);

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> original)
            {
                var setter = AccessTools.PropertySetter(typeof(Cursor), nameof(Cursor.visible));
                var replacement = AccessTools.Method(typeof(IgnoreKitPointer), nameof(SetCursorVisible));
                foreach (var instruction in original)
                {
                    if (instruction.Calls(setter)) instruction.operand = replacement;
                    yield return instruction;
                }
            }

            private static bool Prefix()
            {
                if (!Routing || !plugin.chart) return true;
                var table = MapTableCamera.instance;
                // Vanilla hides the spare quill at the start of each camera update.
                if (plugin.selectedTool != ChartTool.Native) table.kitQuill.gameObject.SetActive(true);
                // Keep native hover updates while typing, but never activate a tool
                // just because a letter matches the game's action binding.
                bool skip = (Editing && GameInput.GetKeyUp(InputName.PickUp) && !Input.GetMouseButtonUp(0)) ||
                    (QuillSelected && Input.GetMouseButton(1)) || Input.GetMouseButton(2);
                if (skip && table.looklight) table.looklight.gameObject.SetActive(false);
                return !skip;
            }
        }

        [HarmonyPatch(typeof(MapChart), "OnLook")]
        private static class HideRulerWhileWriting
        {
            private static bool Prefix(MapChart __instance, ref Vector3 __0)
            {
                if (!Routing || !plugin || plugin.chart != __instance) return true;
                if (plugin.tracing || plugin.naming || plugin.selectedTool != ChartTool.Native) return false;
                if (!plugin.dispatchClick && QuillSelected && plugin.projection != null)
                {
                    var cam = MapTableCamera.instance.cam;
                    var screen = cam.WorldToScreenPoint(__instance.transform.TransformPoint(__0));
                    if (plugin.projection.ToInk(cam, screen, out var inkPoint, out _)) __0 = inkPoint;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(ChartKitButton), "OnActivate")]
        private static class PickTool
        {
            private static void Postfix(ChartKitButton __instance)
            {
                if (!Routing || !plugin.tray) return;
                var selection = plugin.tray.ToolFor(__instance);
                var highlight = MapTableCamera.instance.looklight;
                if (highlight) highlight.gameObject.SetActive(false);
                // Dipping the lettering pen in another inkwell keeps it selected.
                if (selection == ChartTool.Native && __instance.setLineColor > 0 &&
                    plugin.selectedTool == ChartTool.Lettering) return;
                if (selection != ChartTool.Native)
                {
                    if (MapChart.drawing && !CanCancelRuler) return;
                    CancelRuler(plugin.chart);
                    if (!QuillSelected) MapTableCamera.instance.ChangeLineColor(1);
                }
                if (plugin.naming) plugin.CloseName();
                plugin.selectedTool = selection;
                if (selection == ChartTool.Lettering) plugin.ArmPen();
                plugin.ClearStroke();
                plugin.erasing = plugin.quickErase = false;
            }
        }

        [HarmonyPatch(typeof(MapChart), "OnActivate")]
        private static class RouteLeftClick
        {
            private static bool Prefix(MapChart __instance) => !Routing || !plugin || plugin.chart != __instance ||
                plugin.dispatchClick || (!QuillSelected && !plugin.HoveringTool()) ||
                !(Input.GetMouseButtonUp(0) || GameInput.GetKeyUp(InputName.PickUp));

            private static void Postfix(MapChart __instance, Vector3 __0)
            {
                if (!Routing || plugin.chart != __instance) return;
                var width = plugin.NibMultiplier(MapTableCamera.instance.cam, __0);
                plugin.state.RulerClicked(__instance.chartData, plugin.Profile(width, 0f));
            }
        }

        private static bool QuillSelected => MapTableCamera.instance && MapTableCamera.instance.currentLineColor > 0;

        [HarmonyPatch(typeof(MapTableCamera), "Update")]
        private static class MapPan
        {
            internal static bool Available { get; private set; }

            // Match both inputs to the same conditional block and verify that the
            // block sets dragScrolling. Other left-button actions keep their bindings.
            private static int FindGesture(List<CodeInstruction> code, string key, string mouse, int dragging)
            {
                var keyRead = AccessTools.Method(typeof(GameInput), key);
                var mouseRead = AccessTools.Method(typeof(Input), mouse, new[] { typeof(int) });
                var dragField = AccessTools.Field(typeof(MapTableCamera), "dragScrolling");
                int found = -1;
                if (dragField == null) return -1;
                for (int i = 0; i + 6 < code.Count; i++)
                {
                    if (!code[i].LoadsConstant(InputName.PickUp) || !code[i + 1].Calls(keyRead) ||
                        !(code[i + 2].opcode == OpCodes.Brtrue || code[i + 2].opcode == OpCodes.Brtrue_S) ||
                        !code[i + 3].LoadsConstant(0L) || !code[i + 4].Calls(mouseRead) ||
                        !(code[i + 5].opcode == OpCodes.Brfalse || code[i + 5].opcode == OpCodes.Brfalse_S) ||
                        !code[i + 6].labels.Contains((Label)code[i + 2].operand)) continue;

                    var exit = (Label)code[i + 5].operand;
                    int end = code.FindIndex(i + 6, op => op.labels.Contains(exit));
                    if (end < 0) continue;
                    bool writesDrag = false;
                    for (int j = i + 8; j < end; j++)
                        if (code[j - 2].opcode == OpCodes.Ldarg_0 && code[j - 1].LoadsConstant((long)dragging) &&
                            code[j].StoresField(dragField)) writesDrag = true;
                    if (!writesDrag) continue;
                    if (found >= 0) return -1;
                    found = i;
                }
                return found;
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> original)
            {
                var code = new List<CodeInstruction>(original);
                int down = FindGesture(code, "GetKeyDown", "GetMouseButtonDown", 0);
                int held = FindGesture(code, "GetKey", "GetMouseButton", 1);
                int up = FindGesture(code, "GetKeyUp", "GetMouseButtonUp", 0);
                Available = down >= 0 && held > down && up > held;
                if (!Available)
                {
                    Warn("Camera pan gesture changed. Keeping native chart drawing and panning.");
                    return code;
                }
                code[down + 1].operand = AccessTools.Method(typeof(MapPan), nameof(PickupPanDown));
                code[held + 1].operand = AccessTools.Method(typeof(MapPan), nameof(PickupPanHeld));
                code[down + 4].operand = AccessTools.Method(typeof(MapPan), nameof(PanDown));
                code[held + 4].operand = AccessTools.Method(typeof(MapPan), nameof(PanHeld));
                code[up + 4].operand = AccessTools.Method(typeof(MapPan), nameof(PanUp));
                var horizontal = AccessTools.Method(typeof(GameInput), nameof(GameInput.GetPrimaryHorizontal));
                var vertical = AccessTools.Method(typeof(GameInput), nameof(GameInput.GetPrimaryVertical));
                foreach (var op in code)
                {
                    if (op.Calls(horizontal))
                        op.operand = AccessTools.Method(typeof(MapPan), nameof(Horizontal));
                    else if (op.Calls(vertical))
                        op.operand = AccessTools.Method(typeof(MapPan), nameof(Vertical));
                }
                return code;
            }
            private static float Horizontal() => Editing ? 0f : GameInput.GetPrimaryHorizontal();
            private static float Vertical() => Editing ? 0f : GameInput.GetPrimaryVertical();
            private static bool PanDown(int left) => !Routing ? Input.GetMouseButtonDown(left) : Input.GetMouseButtonDown(2) || (!Editing && !QuillSelected && Input.GetMouseButtonDown(left));
            private static bool PanHeld(int left) => !Routing ? Input.GetMouseButton(left) : Input.GetMouseButton(2) || (!Editing && !QuillSelected && Input.GetMouseButton(left));
            private static bool PanUp(int left) => (Routing && Input.GetMouseButtonUp(2)) || Input.GetMouseButtonUp(left);
            private static bool PickupPanDown(InputName action) => (!Routing || (!Editing && !QuillSelected)) && GameInput.GetKeyDown(action);
            private static bool PickupPanHeld(InputName action) => (!Routing || (!Editing && !QuillSelected)) && GameInput.GetKey(action);
        }

        [HarmonyPatch(typeof(StartMenu), "LateUpdate")]
        private static class EscapeClosesChart
        {
            // Close the chart before the pause handlers, just as vanilla closes its other UIs.
            [HarmonyPriority(Priority.First)]
            private static bool Prefix()
            {
                if (escapeFrame == Time.frameCount) return false;
                if (!GameState.playing || GameState.currentlyLoading || !Input.GetKeyDown(KeyCode.Escape)) return true;
                var table = MapTableCamera.instance;
                if (!table || !table.currentMap || (MapChart.drawing && !CanCancelRuler)) return true;
                ExitChart();
                return false;
            }
        }


        // IMGUI may consume Escape before the pause menu polls it.
        private static void ExitChart()
        {
            var table = MapTableCamera.instance;
            if (escapeFrame == Time.frameCount || !table || !table.currentMap) return;
            escapeFrame = Time.frameCount;
            var map = table.currentMap.GetComponent<ShipItemFoldable>();
            if (map && map.mapChart) CancelRuler(map.mapChart);
            plugin.ClearStroke();
            plugin.erasing = plugin.quickErase = plugin.eraseOnPaper = false;
            if (plugin.naming) plugin.CloseName();
            if (plugin.tray) plugin.tray.Hide();
            plugin.selectedTool = ChartTool.Native;
            table.DisableMapCam();
        }

        private static void CancelRuler(MapChart map)
        {
            if (!MapChart.drawing || !CanCancelRuler) return;
            drawingLine.SetValue(map, false);
            currentLine.SetValue(map, null);
            map.chartData.tempLine = null;
            MapChart.drawing = false;
            MapTableCamera.instance.ToggleRuler(false);
            map.UpdateTexture();
        }

        [HarmonyPatch(typeof(MapChart), "LateUpdate")]
        private static class IgnoreChartShortcuts
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> original)
            {
                var readKey = AccessTools.Method(typeof(GameInput), nameof(GameInput.GetKeyDown));
                foreach (var op in original)
                {
                    if (op.Calls(readKey)) op.operand = AccessTools.Method(typeof(IgnoreChartShortcuts), nameof(ReadKey));
                    yield return op;
                }
            }

            private static bool ReadKey(InputName key) => key == InputName.Activate &&
                (Editing || (Routing && plugin && plugin.chart && QuillSelected && Input.GetMouseButtonDown(1)))
                ? false : GameInput.GetKeyDown(key);
        }

        [HarmonyPatch(typeof(ShipItemFoldable), "OnLoad")]
        private static class BindLoadedMap
        {
            private static void Postfix(ShipItemFoldable __instance) => PageState.Bind(__instance);
        }

        [HarmonyPatch(typeof(SaveablePrefab), "Load")]
        private static class RestoreMap
        {
            private static void Postfix(SaveablePrefab __instance) => PageState.Bind(__instance.GetComponent<ShipItemFoldable>());
        }

        [HarmonyPatch(typeof(MapChartTextureRenderer), "Awake")]
        private static class RulerNib
        {
            private static void Postfix(MapChartTextureRenderer __instance)
            {
                ChartRenderer.TaperRulers(__instance);
            }
        }

        [HarmonyPatch(typeof(MapChart), "UpdateTexture")]
        private static class RenderAnnotations
        {
            // Vanilla clears currentLine on completion, but its renderer also draws tempLine.
            private static void Prefix(MapChart __instance)
            {
                if (CanCancelRuler && __instance.chartData?.tempLine != null && !(bool)drawingLine.GetValue(__instance)) __instance.chartData.tempLine = null;
            }

            private static void Postfix(MapChart __instance) => ChartRenderer.Show(__instance);
        }

        private void LateUpdate()
        {
            previewDiameter = 0f;
            var table = MapTableCamera.instance;
            var map = table && table.currentMap ? table.currentMap.GetComponent<ShipItemFoldable>() : null;
            var active = map && map.allowCharting ? map.mapChart : null;
            if (!ReferenceEquals(active, chart))
            {
                erasing = quickErase = eraseOnPaper = false;
                ClearStroke();
                if (naming) CloseName();
                status = "";
                selectedTool = ChartTool.Native;
                if (tray) tray.Hide();
                chart = active;
                projection = null;
                hasInkSurface = false;
                state = chart ? PageState.Bind(map) : null;
                paper = chart ? chart.GetComponent<Collider>() : null;
                if (paper && MapPan.Available && ChartRenderer.BroadNib > 0f)
                {
                    chart.UpdateTexture();
                    var line = ChartRenderer.Template(MapChartTextureRenderer.instance, chart.chartData);
                    hasInkSurface = line;
                    if (line && chart.chartRenderer.GetComponent<MeshFilter>())
                        projection = new ChartProjection(chart, line);
                }
            }
            if (map && chart && (!state || !state.CurrentOwner)) state = PageState.Bind(map);
            if (!Routing || !chart || !paper || Time.timeScale == 0)
            {
                if (tray) tray.Hide();
                return;
            }
            if (!tray && table.kit && table.kitQuill)
            {
                tray = table.gameObject.AddComponent<ToolTray>();
                tray.Install(table);
            }
            if (tray) tray.Open();

            Vector2 mouse = Input.mousePosition;
            if (GameInput.controllerEnabled && table.controllerPointer.gameObject.activeSelf)
                mouse = table.cam.WorldToScreenPoint(table.controllerPointer.position);
            Vector2 position;
            Vector3 world;
            bool onPaper = Hit(table.cam, mouse, out position, out world);
            bool overInk = onPaper && !OverKit(table.cam, mouse);
            // Borrow the cloth without changing the selected pen or its ink.
            bool borrow = QuillSelected && selectedTool != ChartTool.Eraser && Input.GetMouseButton(1);
            if (borrow != quickErase)
            {
                quickErase = borrow;
                erasing = eraseOnPaper = false;
                if (borrow)
                {
                    PlayQuillSound(.4f, .6f);
                    CancelRuler(chart);
                    ClearStroke();
                    canPlaceLabel = false;
                    if (naming) state.SetNameDraft(null);
                }
                else if (naming)
                {
                    state.SetNameDraft(new ChartMark { text = "", color = table.currentLineColor });
                }
                else if (selectedTool == ChartTool.Native && QuillSelected)
                    table.quill.gameObject.SetActive(true);
            }
            // Vanilla explicitly shows the OS cursor when its map ray misses.
            // Keep the tool as the pointer and gate ink separately on overInk.
            if (QuillSelected && Cursor.visible) Cursor.visible = false;
            float toolDepth = onPaper ? Vector3.Dot(table.cam.transform.forward, world - table.cam.transform.position) : ToolTray.CursorDepth;
            if (tray) tray.ShowTip(table, quickErase ? ChartTool.Eraser : selectedTool, mouse, toolDepth);
            if (quickErase)
            {
                EraseAt(overInk, position);
                return;
            }
            if (naming)
            {
                canPlaceLabel = overInk;
                if (overInk)
                {
                    MoveName(table.cam, mouse, position);
                    if (Input.GetMouseButtonDown(0)) Stamp();
                }
                else if (state.NameDraft != null && state.NameDraft.text.Length > 0)
                {
                    state.NameDraft.text = "";
                    chart.UpdateTexture();
                }
                return;
            }
            if (!QuillSelected) erasing = false;
            bool primaryDown = Input.GetMouseButtonDown(0) || GameInput.GetKeyDown(InputName.PickUp);
            bool primaryHeld = Input.GetMouseButton(0) || GameInput.GetKey(InputName.PickUp);
            if (selectedTool == ChartTool.Eraser && primaryDown && overInk)
            {
                PlayQuillSound(.4f, .6f);
                erasing = true;
                eraseOnPaper = false;
            }
            if (erasing)
            {
                EraseAt(overInk, position);
                if (!primaryHeld) erasing = false;
                return;
            }
            if (!QuillSelected || Input.GetMouseButton(2)) { if (held) ClearStroke(); return; }
            if (selectedTool != ChartTool.Native) return;
            float hoverWidth = overInk ? NibMultiplier(table.cam, position) : 0f;
            if (overInk)
            {
                table.quill.position = world;
                previewDiameter = NibPixels;
                previewTip = new Vector2(mouse.x, Screen.height - mouse.y);
                var rig = MapChartTextureRenderer.instance;
                var pending = chart.chartData?.tempLine;
                int color = pending != null && pending.color > 0 ? pending.color : table.currentLineColor;
                var material = rig.lineColors[Mathf.Clamp(color, 0, rig.lineColors.Length - 1)];
                previewColor = material.HasProperty("_Color") ? material.color : Color.black;
                if (MapChart.drawing && pending != null && state)
                {
                    var profile = state.ProfileFor(pending, hoverWidth);
                    previewDiameter *= profile.End / (hoverWidth * ChartRenderer.BroadNib);
                }
            }
            if (!held && overInk && primaryDown)
            {
                status = "";
                held = true;
                ink = table.currentLineColor;
                strokePen = Profile(hoverWidth, taperPixels.Value);
                penDownScreen = mouse;
                points.Add(position);
                strokeSmoother.Begin(position, smoothingMs.Value);
                return;
            }
            if (!held) return;
            bool release = !primaryHeld;
            if (onPaper && (!release || !tracing))
            {
                var tip = strokeSmoother.Advance(position, Time.unscaledDeltaTime);
                bool moved = !tip.Equals(points[points.Count - 1]);
                if (moved) points.Add(tip);
                if (moved && !MapChart.drawing && state && state.CanSave && (tracing || (mouse - penDownScreen).sqrMagnitude >= 16f))
                {
                    if (!tracing)
                    {
                        table.ToggleRuler(false);
                        PlayQuillSound();
                    }
                    tracing = true;
                    UpdateStroke();
                }
            }
            if (overInk && tracing && !release)
            {
                previewDiameter = NibPixels * ChartRenderer.LiveDiameter / (hoverWidth * ChartRenderer.BroadNib);
            }
            if (!onPaper || release)
            {
                if (tracing && draft != null)
                {
                    var finished = draft;
                    finished.path = smoothed.ToArray();
                    ChartRenderer.EndPreview(false);
                    Add(finished);
                }
                else if (onPaper && release && !OverKit(table.cam, mouse))
                {
                    dispatchClick = true;
                    try { chart.OnLook(position); chart.OnActivate(position); }
                    finally { dispatchClick = false; }
                }
                ClearStroke();
            }
        }

        private static ChartKitButton KitAt(Camera cam, Vector2 screen)
        {
            return Physics.Raycast(cam.ScreenPointToRay(screen), out var hit, 160f, 1)
                ? hit.collider.GetComponent<ChartKitButton>() : null;
        }

        private static bool OverKit(Camera cam, Vector2 screen) => KitAt(cam, screen);

        private bool HoveringTool()
        {
            var table = MapTableCamera.instance;
            return tray && tray.ToolFor(KitAt(table.cam, Input.mousePosition)) != ChartTool.Native;
        }

        private bool Hit(Camera cam, Vector2 screen, out Vector2 local, out Vector3 world)
        {
            RaycastHit hit;
            world = Vector3.zero;
            local = Vector2.zero;
            if (!paper.enabled || !paper.Raycast(cam.ScreenPointToRay(screen), out hit, 160f)) return false;
            return InkAt(cam, screen, out local, out world);
        }

        private bool InkAt(Camera cam, Vector2 screen, out Vector2 local, out Vector3 world)
        {
            var ray = cam.ScreenPointToRay(screen);
            if (projection != null) return projection.ToInk(cam, screen, out local, out world);
            bool hit = ChartProjection.Project(ray, chart.transform, out world);
            local = chart.transform.InverseTransformPoint(world);
            return hit;
        }

        private Vector3 ScreenPoint(Camera cam, Vector2 point) => projection != null ? projection.ToScreen(cam, point) : cam.WorldToScreenPoint(chart.transform.TransformPoint(point));

        private void EraseAt(bool overInk, Vector2 position)
        {
            bool changed = false;
            if (overInk)
            {
                ChartRenderer.EnsureShown(chart, state);
                changed = EraserDrag.Sweep(eraseOnPaper ? lastErase : position, position, chart.chartData?.lines, state.Page.marks);
                lastErase = position;
            }
            eraseOnPaper = overInk;
            if (changed)
            {
                state.Save();
                if (state.Page.marks.Count == 0) MapChartTextureRenderer.instance.renderCam.Render();
            }
        }

        private void ClearStroke()
        {
            ChartRenderer.EndPreview(true);
            draft = null;
            held = tracing = false;
            points.Clear();
            smoothed.Clear();
            smoothedSamples = 0;
        }

        private void UpdateStroke()
        {
            // Append a curve from the previous tip. A later sample never moves old ink.
            if (smoothedSamples == 0) { smoothed.Add(points[0]); smoothedSamples = 1; }
            for (; smoothedSamples < points.Count; smoothedSamples++)
            {
                int i = smoothedSamples;
                Vector2 start = points[i - 1], end = points[i];
                Vector2 delta = end - start;
                if (i > 1 && delta.sqrMagnitude > 0f)
                {
                    Vector2 previous = (start - points[i - 2]).normalized;
                    Vector2 bend = (previous - delta.normalized) * (delta.magnitude * 0.5f);
                    for (int j = 1; j < 4; j++)
                    {
                        float t = j / 4f;
                        smoothed.Add(start + delta * t + bend * (t * (1f - t) * (1f - t)));
                    }
                }
                smoothed.Add(end);
            }
            if (draft == null)
            {
                draft = new ChartMark { width = strokePen.width, endRatio = strokePen.endRatio, taperDistance = strokePen.taperDistance, color = ink };
            }
            ChartRenderer.Preview(chart, draft, smoothed);
        }

        private void Add(ChartMark mark)
        {
            state.Page.marks.Add(mark);
            state.Save();
        }


        private float NibMultiplier(Camera cam, Vector2 local)
        {
            Vector3 screen = ScreenPoint(cam, local);
            if (screen.z > 0f && InkAt(cam, (Vector2)screen + Vector2.right * NibPixels, out var edge, out _))
            {
                float diameter = Vector2.Distance(local, edge);
                if (diameter > 0f && ChartRenderer.BroadNib > 0f) return diameter / ChartRenderer.BroadNib;
            }
            return ChartRenderer.DefaultMultiplier;
        }

        private void ArmPen()
        {
            caretIndex = 0;
            label = status = "";
            labelPixels = fontPixels.Value;
            naming = true;
            canPlaceLabel = false;
            anchor = across = up = Vector2.zero;
            state.SetNameDraft(new ChartMark { text = "", color = MapTableCamera.instance.currentLineColor });
        }

        private Vector2 nib;
        private void MoveName(Camera cam, Vector2 mouse, Vector2 position)
        {
            nib = position;
            InkAt(cam, mouse + Vector2.right * labelPixels, out var rightPoint, out _);
            InkAt(cam, mouse + Vector2.up * labelPixels, out var upPoint, out _);
            across = rightPoint - nib;
            up = upPoint - nib;
            RefreshName();
        }

        private void RefreshName()
        {
            var mark = state.NameDraft;
            string text = canPlaceLabel ? label : "";
            anchor = text.Length == 0 ? nib : nib - across * ChartText.RightEdge(text);
            int color = MapTableCamera.instance.currentLineColor;
            if (mark.color != color)
            {
                state.SetNameDraft(new ChartMark { text = text, anchor = anchor, right = across, up = up, color = color });
                return;
            }
            if (mark.text == text && (text.Length == 0 ||
                (mark.anchor.Equals(anchor) && mark.right.Equals(across) && mark.up.Equals(up)))) return;
            mark.text = text;
            mark.anchor = anchor;
            mark.right = across;
            mark.up = up;
            chart.UpdateTexture();
        }

        private static void PlayQuillSound(float minPitch = .9f, float maxPitch = 1.1f)
        {
            var sounds = UISoundPlayer.instance;
            if (sounds) sounds.PlayUISound(UISounds.write, 1f, UnityEngine.Random.Range(minPitch, maxPitch));
        }

        private void Stamp()
        {
            string name = ChartText.Filter(label).Trim();
            if (name.Length == 0 || !canPlaceLabel || Input.GetMouseButton(2)) return;
            if (name != label) { label = name; caretIndex = name.Length; RefreshName(); }
            float width = ChartText.RightEdge(name);
            if (!OnPaper(anchor) || !OnPaper(anchor + across * width) ||
                !OnPaper(anchor - up * 1.2f) || !OnPaper(anchor + across * width - up * 1.2f))
            {
                status = "Name extends off the paper. Shorten it or choose another spot.";
                return;
            }
            var mark = state.NameDraft;
            mark.text = name;
            state.Page.marks.Add(mark);
            ArmPen();
            state.Save();
            PlayQuillSound();
        }

        private bool OnPaper(Vector2 local)
        {
            Camera cam = MapTableCamera.instance.cam;
            Vector2 ignored;
            return Hit(cam, ScreenPoint(cam, local), out ignored, out _);
        }

        private void CloseName()
        {
            if (state && state.NameDraft != null) state.SetNameDraft(null);
            caretIndex = 0;
            naming = false;
            guardFrame = Time.frameCount + 1;
            status = "";
        }

        private Vector2 GuiPoint(Vector2 p)
        {
            Vector3 v = ScreenPoint(MapTableCamera.instance.cam, p);
            return new Vector2(v.x, Screen.height - v.y);
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Repaint && previewDiameter > 0f && !naming && !erasing &&
                chart && MapTableCamera.instance.currentMap && Time.timeScale > 0f)
            {
                float radius = previewDiameter * .5f;
                var rect = new Rect(previewTip.x - radius, previewTip.y - radius, previewDiameter, previewDiameter);
                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 1f, previewColor, 0f, radius);
            }
            if (quickErase || !naming || !chart || !MapTableCamera.instance || !MapTableCamera.instance.currentMap) return;
            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Escape) ExitChart();
                else ReadLetterKey(e);
                e.Use();
            }
            if (canPlaceLabel && e.type == EventType.Repaint && Mathf.Repeat(Time.unscaledTime, 1f) < .6f)
            {
                var caret = GuiPoint(anchor + across * ChartText.EmWidth(label.Substring(0, caretIndex)));
                var oldColor = GUI.color;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(caret.x, caret.y, 1f, labelPixels), Texture2D.whiteTexture);
                GUI.color = oldColor;
            }
            if (status.Length > 0) GUI.Label(new Rect(0, GuiPoint(anchor).y + labelPixels, Screen.width, 30f), status);
        }

        // The map owns every pointer event. Only keyboard input changes the draft.
        private void ReadLetterKey(Event key)
        {
            switch (key.keyCode)
            {
                case KeyCode.LeftArrow: caretIndex = Mathf.Max(0, caretIndex - 1); return;
                case KeyCode.RightArrow: caretIndex = Mathf.Min(label.Length, caretIndex + 1); return;
                case KeyCode.Home: caretIndex = 0; return;
                case KeyCode.End: caretIndex = label.Length; return;
                case KeyCode.Backspace:
                    if (caretIndex == 0) return;
                    label = label.Remove(--caretIndex, 1);
                    break;
                case KeyCode.Delete:
                    if (caretIndex == label.Length) return;
                    label = label.Remove(caretIndex, 1);
                    break;
                default:
                    int room = ChartText.MaxLength - label.Length;
                    if (room <= 0) return;
                    string insert;
                    if ((key.control || key.command) && key.keyCode == KeyCode.V)
                        insert = ChartText.Filter(GUIUtility.systemCopyBuffer ?? "");
                    else if (ChartText.Supports(key.character))
                        insert = key.character.ToString();
                    else return;
                    if (insert.Length == 0) return;
                    if (insert.Length > room) insert = insert.Substring(0, room);
                    label = label.Insert(caretIndex, insert);
                    caretIndex += insert.Length;
                    break;
            }
            status = "";
            if (canPlaceLabel) RefreshName();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) { ClearStroke(); erasing = false; previewDiameter = 0f; }
        }
    }
}


