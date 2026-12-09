using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FreehandCharting
{
    internal static class ChartStorage
    {
        internal static bool IsInvalidData(Exception ex) => ex is IOException || ex is InvalidDataException ||
            ex is FormatException || ex is ArgumentException || ex is OverflowException;

        private static float Number(BinaryReader input)
        {
            float value = input.ReadSingle();
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException("Invalid chart coordinate or width.");
            return value;
        }
        private static void Point(BinaryWriter output, Vector2 p)
        {
            output.Write(p.x);
            output.Write(p.y);
        }

        private static Vector2 Point(BinaryReader input)
        {
            return new Vector2(Number(input), Number(input));
        }

        // A separate mod-data entry leaves vanilla ChartLine objects fully readable.
        // Match both slot and geometry so a changed vanilla line cannot inherit stale styling.
        internal static string EncodeWidths(List<ChartLine> lines, Dictionary<ChartLine, PenProfile> widths)
        {
            if (widths.Count == 0) return null;
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    if (line == null || !widths.TryGetValue(line, out var pen)) continue;
                    writer.Write(i);
                    writer.Write(line.startX); writer.Write(line.startY);
                    writer.Write(line.endX); writer.Write(line.endY);
                    writer.Write(line.color); writer.Write(pen.width);
                    writer.Write(pen.endRatio);
                }
                return buffer.Length == 0 ? null : Convert.ToBase64String(buffer.ToArray());
            }
        }

        internal static Dictionary<ChartLine, PenProfile> DecodeWidths(string encoded, List<ChartLine> lines)
        {
            var widths = new Dictionary<ChartLine, PenProfile>();
            using (var buffer = new MemoryStream(Convert.FromBase64String(encoded)))
            using (var reader = new BinaryReader(buffer))
            {
                while (buffer.Position < buffer.Length)
                {
                    int i = reader.ReadInt32();
                    float x = Number(reader), y = Number(reader), ex = Number(reader), ey = Number(reader);
                    int color = reader.ReadInt32();
                    float width = Number(reader);
                    var pen = new PenProfile(width, Number(reader));
                    if (width <= 0f || pen.endRatio < 0f) throw new InvalidDataException("Invalid ruler width.");
                    var line = i >= 0 && i < lines.Count ? lines[i] : null;
                    if (line != null && line.startX == x && line.startY == y && line.endX == ex && line.endY == ey &&
                        line.color == color) widths[line] = pen;
                }
            }
            return widths;
        }

        internal static string Encode(ChartPage page)
        {
            using (var buffer = new MemoryStream())
            using (var output = new BinaryWriter(buffer))
            {
                foreach (var mark in page.marks)
                {
                    output.Write(mark.IsLabel);
                    output.Write(mark.color);
                    if (mark.IsLabel)
                    {
                        output.Write(mark.text);
                        Point(output, mark.anchor);
                        Point(output, mark.right);
                        Point(output, mark.up);
                    }
                    else
                    {
                        output.Write(mark.width);
                        output.Write(mark.endRatio);
                        output.Write(mark.taperDistance);
                        output.Write(mark.path.Length);
                        foreach (var p in mark.path) Point(output, p);
                    }
                }
                output.Flush();
                return Convert.ToBase64String(buffer.ToArray());
            }
        }

        internal static ChartPage Decode(string data)
        {
            var page = new ChartPage();
            using (var buffer = new MemoryStream(Convert.FromBase64String(data)))
            using (var input = new BinaryReader(buffer))
            {
                while (buffer.Position < buffer.Length)
                {
                    byte kind = input.ReadByte();
                    if (kind > 1) throw new InvalidDataException("Invalid chart mark type.");
                    var mark = new ChartMark { color = input.ReadInt32() };
                    if (kind == 1)
                    {
                        mark.text = input.ReadString();
                        if (mark.text.Length == 0) throw new InvalidDataException("Empty chart label.");
                        mark.anchor = Point(input);
                        mark.right = Point(input);
                        mark.up = Point(input);
                    }
                    else
                    {
                        mark.width = Number(input);
                        mark.endRatio = Number(input);
                        mark.taperDistance = Number(input);
                        if (mark.width <= 0f || mark.endRatio < 0f || mark.taperDistance <= 0f)
                            throw new InvalidDataException("Invalid freehand pen profile.");
                        int count = input.ReadInt32();
                        if (count < 2 || count > (buffer.Length - buffer.Position) / 8)
                            throw new InvalidDataException("Invalid Freehand Charting stroke length.");
                        mark.path = new Vector2[count];
                        for (int i = 0; i < count; i++) mark.path[i] = Point(input);
                    }
                    page.marks.Add(mark);
                }
            }
            return page;
        }
    }
}
