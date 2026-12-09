using System;
using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    [Serializable]
    public sealed class ChartMark
    {
        public Vector2[] path;
        public float width;
        internal float endRatio, taperDistance;
        internal PenProfile Pen => new PenProfile(width, endRatio, taperDistance);
        public int color;
        public string text;
        public Vector2 anchor, right, up;
        public bool IsLabel => !string.IsNullOrEmpty(text);
    }

    [Serializable]
    public sealed class ChartPage
    {
        public List<ChartMark> marks = new List<ChartMark>();
    }

    internal sealed class PageState : MonoBehaviour
    {
        internal ChartPage Page = new ChartPage();
        internal int Revision;
        private SaveablePrefab owner;
        private Dictionary<string, string> loadedData;
        private int loadedId;
        private bool pageReadable, widthsReadable;
        private string Key => FreehandCharting.Id + ".v1." + owner.instanceId;
        private string RulerKey => FreehandCharting.Id + ".rulerwidths.v1." + owner.instanceId;
        private List<ChartLine> boundLines;
        private Dictionary<ChartLine, PenProfile> rulerWidths = new Dictionary<ChartLine, PenProfile>();
        private ChartLine pendingRuler;
        private PenProfile pendingWidth;

        internal void RulerClicked(ChartData data, PenProfile width)
        {
            if (data.tempLine != null && data.tempLine.color > 0)
            {
                if (pendingRuler != data.tempLine)
                {
                    pendingRuler = data.tempLine;
                    pendingWidth = width;
                }
                return;
            }
            if (pendingRuler != null && data.lines.Count != 0 && data.lines[data.lines.Count - 1] == pendingRuler)
            {
                rulerWidths[pendingRuler] = pendingWidth;
                SaveWidths();
            }
            pendingRuler = null;
        }

        internal PenProfile ProfileFor(ChartLine line, float fallback)
        {
            if (line == null) return PenProfile.NativeRuler(fallback);
            if (line == pendingRuler) return pendingWidth;
            return rulerWidths.TryGetValue(line, out var value) ? value : PenProfile.NativeRuler(fallback);
        }

        private void SaveWidths()
        {
            if (!CurrentOwner || !widthsReadable || boundLines == null) return;
            string encoded = ChartStorage.EncodeWidths(boundLines, rulerWidths);
            if (encoded == null) GameState.modData.Remove(RulerKey);
            else GameState.modData[RulerKey] = encoded;
        }

        internal static PageState Bind(ShipItemFoldable item)
        {
            if (!item || !item.mapChart) return null;
            var state = item.mapChart.GetComponent<PageState>();
            if (!state) state = item.mapChart.gameObject.AddComponent<PageState>();
            var saveable = item.GetComponent<SaveablePrefab>();
            if (saveable && saveable.instanceId != 0)
            {
                state.owner = saveable;
                state.Restore();
            }
            return state;
        }

        // LoadGame assigns the saved modData dictionary after restoring the loose maps.
        internal void Restore()
        {
            if (!owner || GameState.modData == null) return;
            bool newSave = !CurrentOwner;
            if (newSave)
            {
                loadedData = GameState.modData;
                loadedId = owner.instanceId;
                pageReadable = false;
                widthsReadable = true;
                try
                {
                    Page = loadedData.TryGetValue(Key, out string data) ? ChartStorage.Decode(data) : new ChartPage();
                    pageReadable = true;
                }
                catch (Exception ex) when (ChartStorage.IsInvalidData(ex))
                {
                    Page = new ChartPage();
                    FreehandCharting.Warn("Preserving unreadable chart annotations for map " + loadedId + ": " + ex.Message);
                }
                Revision++;
            }
            var lines = GetComponent<MapChart>().chartData?.lines;
            if (newSave || !ReferenceEquals(boundLines, lines))
            {
                boundLines = lines;
                rulerWidths.Clear();
                pendingRuler = null;
                if (widthsReadable && lines != null && loadedData.TryGetValue(RulerKey, out string data))
                {
                    try { rulerWidths = ChartStorage.DecodeWidths(data, lines); }
                    catch (Exception ex) when (ChartStorage.IsInvalidData(ex))
                    {
                        widthsReadable = false;
                        FreehandCharting.Warn("Preserving unreadable ruler widths for map " + loadedId + ": " + ex.Message);
                    }
                }
            }
        }

        internal bool CurrentOwner => owner && loadedId != 0 && owner.instanceId == loadedId &&
            loadedData != null && ReferenceEquals(loadedData, GameState.modData);
        internal bool CanSave => CurrentOwner && pageReadable;

        internal ChartMark NameDraft { get; private set; }

        internal void SetNameDraft(ChartMark draft)
        {
            NameDraft = draft;
            Revision++;
            GetComponent<MapChart>().UpdateTexture();
        }

        internal IEnumerable<ChartMark> VisibleMarks()
        {
            foreach (var mark in Page.marks)
                yield return mark;
            if (NameDraft != null) yield return NameDraft;
        }

        internal void Save()
        {
            if (!CanSave) return;
            SaveWidths();
            if (Page.marks.Count == 0) GameState.modData.Remove(Key);
            else GameState.modData[Key] = ChartStorage.Encode(Page);
            Revision++;
            GetComponent<MapChart>().UpdateTexture();
        }
    }
}
