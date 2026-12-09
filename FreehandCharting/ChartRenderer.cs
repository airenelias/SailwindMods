using System;
using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    // The vanilla camera already bakes ink into the physical map's own render texture.
    // Keep our objects beside its pool, which vanilla assumes contains only two-point lines.
    internal static class ChartRenderer
    {
        private static GameObject root;
        private static PageState shown;
        private static ChartLabel draftText;
        internal static readonly Dictionary<ChartMark, ChartStroke> Ribbons = new Dictionary<ChartMark, ChartStroke>();
        private static int revision;
        internal static void Clear()
        {
            if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
            Ribbons.Clear();
            draftText = null;
            shown = null;
            root = null;
        }

        private static ChartStroke live;
        private static MapChart liveChart;
        internal static float DefaultMultiplier { get; private set; }
        internal static float BroadNib { get; private set; }
        internal static float FineNib { get; private set; }
        internal static float LiveDiameter => live ? live.TipDiameter : 0f;

        internal static void TaperRulers(MapChartTextureRenderer rig)
        {
            var prefab = rig.linePrefab ? rig.linePrefab.GetComponent<LineRenderer>() : null;
            if (!prefab)
            {
                BroadNib = FineNib = DefaultMultiplier = 0f;
                FreehandCharting.Warn("Chart line prefab has no LineRenderer. Keeping the native chart controls.");
                return;
            }
            DefaultMultiplier = prefab.widthMultiplier;
            var original = prefab.widthCurve;
            float a = original.Evaluate(0f), b = original.Evaluate(1f);
            BroadNib = Mathf.Max(a, b);
            FineNib = Mathf.Min(a, b);
            prefab.widthCurve = AnimationCurve.Linear(0f, BroadNib, 1f, FineNib);
        }

        // Style comes from the prefab. Local-space lines also need the live
        // transform of a native pool member, including on an empty chart.
        internal static LineRenderer Template(MapChartTextureRenderer rig, ChartData data)
        {
            if (!rig || !rig.linePrefab) return null;
            var prefab = rig.linePrefab.GetComponent<LineRenderer>();
            if (!prefab || prefab.useWorldSpace) return prefab;
            if (data?.lines != null)
            {
                for (int i = 0; i < data.lines.Count; i++)
                {
                    var active = RulerAt(rig, i, data.lines[i]);
                    if (active) return active;
                }
                var pending = RulerAt(rig, data.lines.Count, data.tempLine);
                if (pending) return pending;
            }
            // On a blank chart the pool is inactive. Use its coordinate frame
            // only if all plausible template instances agree on that frame.
            LineRenderer candidate = null;
            foreach (Transform child in rig.transform)
            {
                var line = child.GetComponent<LineRenderer>();
                if (!line || line.useWorldSpace || line.positionCount != 2 || child.gameObject.layer != prefab.gameObject.layer ||
                    (line.sharedMaterial != prefab.sharedMaterial && Array.IndexOf(rig.lineColors, line.sharedMaterial) < 0)) continue;
                if (candidate && candidate.transform.localToWorldMatrix != child.localToWorldMatrix) return null;
                candidate = line;
            }
            return candidate;
        }

        internal static LineRenderer RulerAt(MapChartTextureRenderer rig, int index, ChartLine line)
        {
            if (!rig || line == null || index >= rig.transform.childCount) return null;
            var native = rig.transform.GetChild(index).GetComponent<LineRenderer>();
            if (!native || !native.gameObject.activeSelf || native.positionCount != 2) return null;
            if (!native.GetPosition(0).Equals(new Vector3(line.startX, line.startY, 0f)) ||
                !native.GetPosition(1).Equals(new Vector3(line.endX, line.endY, 0f))) return null;
            return native;
        }

        internal static void Preview(MapChart chart, ChartMark mark, IList<Vector2> path)
        {
            var rig = MapChartTextureRenderer.instance;
            if (!live || rig.renderCam.targetTexture != chart.chartRenderer.material.mainTexture)
                chart.UpdateTexture();
            if (!live)
            {
                var template = Template(rig, chart.chartData);
                if (!template) return;
                var obj = new GameObject("Freehand Charting wet stroke");
                obj.hideFlags = HideFlags.DontSave;
                obj.layer = template.gameObject.layer;
                if (!template.useWorldSpace)
                {
                    obj.transform.SetPositionAndRotation(template.transform.position, template.transform.rotation);
                    obj.transform.localScale = template.transform.lossyScale;
                }
                live = obj.AddComponent<ChartStroke>();
                liveChart = chart;
                live.Initialize(template, rig.lineColors[mark.color], mark.Pen, rig.renderCam);
            }
            live.gameObject.SetActive(true);
            live.Extend(path);
            rig.renderCam.Render();
        }

        internal static void EndPreview(bool repaint)
        {
            if (!live) return;
            live.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(live.gameObject);
            live = null;
            var chart = liveChart;
            liveChart = null;
            if (repaint && chart)
            {
                chart.UpdateTexture();
                MapChartTextureRenderer.instance.renderCam.Render();
            }
        }

        internal static void EnsureShown(MapChart chart, PageState state)
        {
            if (MapChartTextureRenderer.instance.renderCam.targetTexture != chart.chartRenderer.material.mainTexture ||
                (state.Page.marks.Count > 0 && (state != shown || revision != state.Revision))) chart.UpdateTexture();
        }

        internal static void Show(MapChart chart)
        {
            if (live) live.gameObject.SetActive(liveChart == chart);
            var state = chart.GetComponent<PageState>();
            if (state) state.Restore();
            var data = chart.chartData;
            var pool = MapChartTextureRenderer.instance;
            if (data?.lines != null && pool)
            {
                float fallback = DefaultMultiplier;
                int count = data.lines.Count + (data.tempLine != null ? 1 : 0);
                for (int i = 0; i < count && i < pool.transform.childCount; i++)
                {
                    var line = i < data.lines.Count ? data.lines[i] : data.tempLine;
                    var profile = state ? state.ProfileFor(line, fallback) : PenProfile.NativeRuler(fallback);
                    var renderer = RulerAt(pool, i, line);
                    if (renderer && BroadNib > 0f) profile.ApplyRuler(renderer);
                }
            }
            if (!state || (state.Page.marks.Count == 0 && state.NameDraft == null))
            {
                if (root)
                {
                    Clear();
                    MapChartTextureRenderer.instance.renderCam.Render();
                }
                return;
            }
            if (root && state == shown && revision == state.Revision)
            {
                if (draftText && state.NameDraft != null && !draftText.Matches(state.NameDraft))
                {
                    draftText.SetText(state.NameDraft);
                    MapChartTextureRenderer.instance.renderCam.Render();
                }
                return;
            }
            Clear();
            var rig = MapChartTextureRenderer.instance;
            var template = Template(rig, data);
            if (!template || BroadNib <= 0f) return;
            root = new GameObject("Freehand Charting rendering");
            root.hideFlags = HideFlags.DontSave;
            if (!template.useWorldSpace)
            {
                root.transform.position = template.transform.position;
                root.transform.rotation = template.transform.rotation;
                root.transform.localScale = template.transform.lossyScale;
            }
            foreach (var mark in state.VisibleMarks())
            {
                if (mark == null) continue;
                int index = Mathf.Clamp(mark.color, 0, rig.lineColors.Length - 1);
                var material = rig.lineColors[index];
                bool isLabel = mark.IsLabel || mark == state.NameDraft;
                var child = new GameObject(isLabel ? "Chart label" : "Chart stroke");
                child.layer = template.gameObject.layer;
                child.transform.SetParent(root.transform, false);
                if (isLabel)
                {
                    var text = child.AddComponent<ChartLabel>();
                    if (mark == state.NameDraft) draftText = text;
                    text.Initialize(mark, material, template.sortingOrder + 2);
                }
                else if (mark.path != null && mark.path.Length >= 2)
                {
                    var ribbon = child.AddComponent<ChartStroke>();
                    ribbon.Initialize(template, material, mark.Pen, rig.renderCam);
                    ribbon.Extend(mark.path);
                    Ribbons[mark] = ribbon;
                }
            }
            shown = state;
            revision = state.Revision;
            // Another map can take the same camera later this frame while loose items load.
            rig.renderCam.Render();
        }
    }
}
