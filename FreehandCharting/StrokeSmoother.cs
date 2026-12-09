using System;
using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    internal sealed class StrokeSmoother
    {
        private struct Sample
        {
            public double time;
            public Vector2 point;
            public Sample(double time, Vector2 point) { this.time = time; this.point = point; }
        }

        private readonly List<Sample> samples = new List<Sample>();
        private double time, window;

        internal void Begin(Vector2 start, float milliseconds)
        {
            time = 0;
            window = milliseconds / 1000.0;
            samples.Clear();
            samples.Add(new Sample(-window, start));
            samples.Add(new Sample(0, start));
        }

        internal Vector2 Advance(Vector2 point, float seconds)
        {
            if (window == 0) return point;
            if (seconds > 0) time += seconds;
            var sample = new Sample(time, point);
            if (samples[samples.Count - 1].time == time) samples[samples.Count - 1] = sample;
            else samples.Add(sample);

            double start = time - window;
            int first = 0;
            while (first + 1 < samples.Count && samples[first + 1].time <= start) first++;
            if (first > 0) samples.RemoveRange(0, first);

            // The weight rises from zero to a peak halfway through the window,
            // then falls to zero. Split a pointer segment if it crosses that peak.
            double middle = start + window * .5;
            Vector2 offset = Vector2.zero;
            for (int i = 1; i < samples.Count; i++)
            {
                var a = samples[i - 1];
                var b = samples[i];
                double from = Math.Max(start, a.time);
                var left = Vector2.Lerp(a.point, b.point, (float)((from - a.time) / (b.time - a.time))) - point;
                var right = b.point - point;
                double leftWeight = 1 - Math.Abs(from - middle) * 2 / window;
                double rightWeight = 1 - Math.Abs(b.time - middle) * 2 / window;
                if (from < middle && middle < b.time)
                {
                    var peak = Vector2.Lerp(left, right, (float)((middle - from) / (b.time - from)));
                    offset += Integrate(left, peak, leftWeight, 1, (middle - from) / window);
                    left = peak;
                    leftWeight = 1;
                    from = middle;
                }
                offset += Integrate(left, right, leftWeight, rightWeight, (b.time - from) / window);
            }
            return point + offset;
        }

        private static Vector2 Integrate(Vector2 left, Vector2 right, double leftWeight, double rightWeight, double duration)
        {
            // Exact integral of a linear path times a linear weight. Dividing by
            // the area of the unit triangle (1/2) normalizes the filtered point.
            return left * (float)(duration * (2 * leftWeight + rightWeight) / 3)
                 + right * (float)(duration * (leftWeight + 2 * rightWeight) / 3);
        }
    }
}
