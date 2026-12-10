using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    internal static class ChartText
    {
        internal const int MaxLength = 48;
        private const int Size = 96;
        private static Font font;
        internal static Material Material { get; private set; }

        // Unity's HasCharacter includes OS fallback fonts. Keep input to Mayonice's own repertoire.
        private const string Extra = "¡¢£¤¥¨±´¸¿ıŁłŒœŠšŸŽžˆˇ˚˜‘’‚“”„…‰⁄€";
        internal static bool Supports(char c) =>
            c >= ' ' && c <= '~' || c >= '\u00c0' && c <= '\u00ff' || Extra.IndexOf(c) >= 0;

        internal static void Load(Font face)
        {
            font = face;
            // Dynamic font atlases contain alpha only; the text shader supplies the ink RGB.
            Material = new Material(Shader.Find("GUI/Text Shader")) { mainTexture = font.material.mainTexture, name = "Mayonice" };
            font.material = Material;
        }

        internal static void Release()
        {
            Object.Destroy(Material);
            Material = null;
            font = null;
        }

        internal static string Filter(string text)
        {
            int first = 0;
            while (first < text.Length && first < MaxLength && Supports(text[first])) first++;
            if (first == text.Length) return text;
            var clean = new System.Text.StringBuilder(MaxLength);
            clean.Append(text, 0, first);
            for (int i = first; i < text.Length && clean.Length < MaxLength; i++)
                if (Supports(text[i])) clean.Append(text[i]);
            return clean.ToString();
        }

        private static IEnumerable<(CharacterInfo glyph, float pen, char character)> Layout(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            font.RequestCharactersInTexture(text, Size);
            float pen = 0f;
            foreach (char c in text)
            {
                if (!font.GetCharacterInfo(c, out CharacterInfo glyph, Size)) continue;
                yield return (glyph, pen, c);
                pen += glyph.advance;
            }
        }

        internal static float EmWidth(string text)
        {
            float length = 0;
            foreach (var p in Layout(text)) length = p.pen + p.glyph.advance;
            return length / Size;
        }

        internal static float RightEdge(string text)
        {
            float edge = 0f;
            foreach (var p in Layout(text))
                edge = Mathf.Max(edge, p.pen + Mathf.Max(p.glyph.advance, p.glyph.maxX));
            return edge / Size;
        }

        // The label mesh and eraser use the same four corners for each visible character.
        private static IEnumerable<Letter> Letters(ChartMark mark)
        {
            foreach (var p in Layout(mark.text))
            {
                var g = p.glyph;
                if (p.character == ' ' || g.glyphWidth == 0 || g.glyphHeight == 0) continue;
                var a = mark.anchor + (p.pen + g.minX) / Size * mark.right + (g.maxY - font.ascent) / (float)Size * mark.up;
                var right = mark.right * (g.glyphWidth / (float)Size);
                var down = -mark.up * (g.glyphHeight / (float)Size);
                yield return new Letter { a = a, b = a + right, c = a + right + down, d = a + down, glyph = g };
            }
        }

        private struct Letter
        {
            internal Vector2 a, b, c, d;
            internal CharacterInfo glyph;
        }

        internal static bool Touches(ChartMark mark, Vector2 from, Vector2 to)
        {
            foreach (var l in Letters(mark))
                if (EraserDrag.HitsTriangle(from, to, l.a, l.b, l.c) ||
                    EraserDrag.HitsTriangle(from, to, l.a, l.c, l.d)) return true;
            return false;
        }

        internal static void SetMesh(Mesh mesh, ChartMark mark)
        {
            var vertices = new List<Vector3>(); var uv = new List<Vector2>();
            var indices = new List<int>();
            foreach (var l in Letters(mark))
            {
                int i = vertices.Count;
                vertices.Add(l.a); vertices.Add(l.b); vertices.Add(l.c); vertices.Add(l.d);
                uv.Add(l.glyph.uvTopLeft); uv.Add(l.glyph.uvTopRight);
                uv.Add(l.glyph.uvBottomRight); uv.Add(l.glyph.uvBottomLeft);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
            }
            mesh.Clear();
            mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetTriangles(indices, 0);
        }

        internal static bool IsFace(Font face) => face == font;
    }

    internal sealed class ChartLabel : MonoBehaviour
    {
        private Mesh mesh;
        private readonly ChartMark current = new ChartMark();
        private bool updating;
        internal bool Matches(ChartMark mark) => current.text == mark.text && current.anchor.Equals(mark.anchor)
            && current.right.Equals(mark.right) && current.up.Equals(mark.up);

        internal void Initialize(ChartMark mark, Material ink, int order)
        {
            mesh = new Mesh { name = "Mayonice chart name" };
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ChartText.Material;
            renderer.sortingOrder = order;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", ink.color);
            renderer.SetPropertyBlock(properties);
            Font.textureRebuilt += RefreshUVs;
            SetText(mark);
        }

        // Unity can move glyphs when the dynamic font texture grows.
        private void RefreshUVs(Font face)
        {
            if (!updating && mesh && ChartText.IsFace(face)) SetText(current);
        }

        internal void SetText(ChartMark mark)
        {
            current.text = mark.text;
            current.anchor = mark.anchor; current.right = mark.right; current.up = mark.up;
            updating = true;
            try { ChartText.SetMesh(mesh, current); }
            finally { updating = false; }
        }

        private void OnDestroy()
        {
            Font.textureRebuilt -= RefreshUVs;
            if (mesh) Destroy(mesh);
        }
    }
}
