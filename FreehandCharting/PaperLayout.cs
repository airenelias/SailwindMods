using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    internal sealed class PaperLayout
    {
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;
        internal readonly float Scale;

        private PaperLayout(Vector3 position, Quaternion rotation, float scale)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        internal static bool TryGet(string scenery, out PaperLayout pose) => Stalls.TryGetValue(scenery, out pose);

        // Gold Rock, New Port and Oasis have half-scale scenery and double-scale stock.
        private static readonly Dictionary<string, PaperLayout> Stalls = new Dictionary<string, PaperLayout>
        {
            { "island 15 M (Fort) scenery", new PaperLayout(
                new Vector3(-76.35069f, 3.07181549f, 43.6797f),
                new Quaternion(-0.7020929f, 0.08405731f, -0.08405731f, -0.7020928f), 1f) },
            { "island 1 A (gold rock) scenery", new PaperLayout(
                new Vector3(1524.86279f, 7.006022f, -385.770172f),
                new Quaternion(-0.3283891f, 0.6262273f, -0.6262273f, -0.328389078f), 2f) },
            { "island 9 E (dragon cliffs) scenery", new PaperLayout(
                new Vector3(-88.34539f, 4.51888037f, -545.087341f),
                new Quaternion(-0.410958976f, -0.0996836051f, 0.5210461f, 0.741408765f), 1f) },
            { "island 21 M (siren song) scenery", new PaperLayout(
                new Vector3(28.392767f, 2.16700029f, 31.27792f),
                new Quaternion(0.204769239f, 0.6768084f, -0.6768084f, 0.204769239f), 1f) },
            { "island 12 E (new port) scenery", new PaperLayout(
                new Vector3(278.40155f, 2.66063786f, -305.9556f),
                new Quaternion(-0.0194650888f, -0.7723475f, 0.6346257f, -0.0187290013f), 2f) },
            { "island 20 A (oasis) scenery", new PaperLayout(
                new Vector3(74.59588f, 17.6908379f, -141.737778f),
                new Quaternion(-0.07690091f, -0.7776526f, 0.6165473f, -0.09598035f), 2f) },
            { "island lagoon Temple scenery", new PaperLayout(
                new Vector3(-4.75052547f, 1.016201f, -1.82049549f),
                new Quaternion(0.455135077f, -0.5449167f, 0.475710779f, 0.5192467f), 1f) },
            { "island scenery Lagoon Shipyard", new PaperLayout(
                new Vector3(-30.84426f, 2.27345037f, 155.650391f),
                new Quaternion(0.003688571f, -0.7689554f, -0.6386132f, -0.0294474121f), 1f) },
            { "island 41 scenery", new PaperLayout(
                new Vector3(39.4929428f, 27.61f, 17.8834686f),
                new Quaternion(-0.5837593f, 0.399030179f, -0.399030179f, -0.5837593f), 1f) }
        };
    }
}
