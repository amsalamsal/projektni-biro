using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Model;

namespace SiteDesignPro.Core.Catalog
{
    /// <summary>One coloured face of a sign's front view: the outer loop first, then its holes (metres).</summary>
    public sealed class TrafficSignFace
    {
        public TrafficSignFace(IReadOnlyList<IReadOnlyList<Vec2>> loops) => Loops = loops;

        public IReadOnlyList<IReadOnlyList<Vec2>> Loops { get; }
    }

    /// <summary>Faces of one colour, drawn in order (the farther ones first).</summary>
    public sealed class TrafficSignLayer
    {
        public TrafficSignLayer(byte r, byte g, byte b, IReadOnlyList<TrafficSignFace> faces)
        {
            R = r;
            G = g;
            B = b;
            Faces = faces;
        }

        public byte R { get; }

        public byte G { get; }

        public byte B { get; }

        public IReadOnlyList<TrafficSignFace> Faces { get; }
    }

    /// <summary>
    /// A traffic sign from the user's SketchUp models: name, group and its front view as seen by the driver
    /// (x across the sign from the axis of the post, y up from the ground, metres). The 3D model is the SketchUp
    /// component Assets/Traffic/road.traffic_sign/znakovi/&lt;id&gt;.skp.
    /// </summary>
    public sealed class TrafficSign
    {
        public string Id { get; internal set; } = string.Empty;

        public string Name { get; internal set; } = string.Empty;

        public string Group { get; internal set; } = string.Empty;

        /// <summary>Overall height of the sign with its post, metres.</summary>
        public double Height { get; internal set; }

        public double Left { get; internal set; }

        public double Right { get; internal set; }

        /// <summary>Lower edge of the plate(s) above the ground, metres.</summary>
        public double Bottom { get; internal set; }

        public double Top { get; internal set; }

        public double Width => Right - Left;

        public double PlateHeight => Top - Bottom;

        public IReadOnlyList<TrafficSignLayer> Layers { get; internal set; } = Array.Empty<TrafficSignLayer>();

        private static double LoopArea(IReadOnlyList<Vec2> loop)
        {
            double a = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                Vec2 p = loop[i], q = loop[(i + 1) % loop.Count];
                a += (p.X * q.Y) - (q.X * p.Y);
            }

            return Math.Abs(a / 2);
        }

        /// <summary>Panel shape for the simple sign generator (circle, triangle, rectangle), guessed from the outline.</summary>
        public string Shape
        {
            get
            {
                if (Layers.Count == 0)
                {
                    return "rectangle";
                }

                // the largest face is the plate itself; how much of its bounding box it fills tells its shape
                double area = Layers.SelectMany(l => l.Faces).Max(f => LoopArea(f.Loops[0]));
                double box = Width * PlateHeight;
                double fill = box > 1e-9 ? area / box : 1;
                if (fill > 0.9)
                {
                    return "rectangle";
                }

                return fill > 0.65 ? "circle" : "triangle";
            }
        }
    }

    /// <summary>The traffic-sign catalogue (shared/catalog/traffic-signs.json, embedded).</summary>
    public static class TrafficSigns
    {
        /// <summary>Element type and parameter that carry the chosen sign.</summary>
        public const string TypeId = "road.traffic_sign";

        public const string Parameter = "signCode";

        /// <summary>Value of the parameter when no sign is chosen (the simple generated sign).</summary>
        public const string None = "none";

        private static readonly Lazy<Catalogue> Embedded = new Lazy<Catalogue>(() =>
        {
            using Stream? s = typeof(TrafficSigns).Assembly.GetManifestResourceStream("SiteDesignPro.Catalog.traffic-signs.json");
            if (s == null)
            {
                return new Catalogue(new List<(string, string)>(), new List<TrafficSign>());
            }

            using var r = new StreamReader(s);
            return Parse(r.ReadToEnd());
        });

        public static IReadOnlyList<TrafficSign> All => Embedded.Value.Signs;

        /// <summary>Groups in display order: (id, name).</summary>
        public static IReadOnlyList<(string Id, string Name)> Groups => Embedded.Value.Groups;

        public static TrafficSign? Find(string? id) => id == null ? null : Embedded.Value.ById.TryGetValue(id, out TrafficSign? s) ? s : null;

        /// <summary>
        /// Writes the chosen sign into the parameters, with the plate size, shape and height of its model, so the
        /// schedules and the simple generated sign (when the model is missing) match it.
        /// </summary>
        public static void Apply(TrafficSign sign, ParameterSet p)
        {
            p[Parameter] = ParamValue.Of(sign.Id);
            p["plateWidth"] = ParamValue.Of(Math.Round(Math.Max(sign.Width, 0.05), 3));
            p["plateHeight"] = ParamValue.Of(Math.Round(Math.Max(sign.PlateHeight, 0.05), 3));
            p["plateBottom"] = ParamValue.Of(Math.Round(Math.Max(sign.Bottom, 0), 3));
            p["postHeight"] = ParamValue.Of(Math.Round(Math.Min(Math.Max(sign.Height, 0.3), 15), 3));
            p["plateShape"] = ParamValue.Of(sign.Shape);
        }

        /// <summary>
        /// After an edit: when the sign itself was changed (not only its height or plate), the new sign brings its
        /// own plate and height, so its 3D model is not stretched to the old sign's size. True when applied.
        /// </summary>
        public static bool FollowChoice(string? previous, ParameterSet p)
        {
            string now = p.Text(Parameter, None);
            if (string.Equals(now, previous ?? None, StringComparison.Ordinal) || Find(now) is not TrafficSign sign)
            {
                return false;
            }

            Apply(sign, p);
            return true;
        }

        public static string GroupName(string id) => Groups.FirstOrDefault(g => g.Id == id).Name ?? id;

        /// <summary>Reads a catalogue file (mm in the file, metres in memory).</summary>
        public static Catalogue Parse(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            var groups = new List<(string, string)>();
            if (root.TryGetProperty("groups", out JsonElement gs))
            {
                foreach (JsonElement g in gs.EnumerateArray())
                {
                    groups.Add((g.GetProperty("id").GetString() ?? string.Empty, g.GetProperty("name").GetString() ?? string.Empty));
                }
            }

            var signs = new List<TrafficSign>();
            foreach (JsonElement s in root.GetProperty("signs").EnumerateArray())
            {
                JsonElement face = s.GetProperty("face");
                var layers = new List<TrafficSignLayer>();
                foreach (JsonElement l in s.GetProperty("layers").EnumerateArray())
                {
                    int[] rgb = l.GetProperty("rgb").EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    var faces = new List<TrafficSignFace>();
                    foreach (JsonElement f in l.GetProperty("faces").EnumerateArray())
                    {
                        var loops = new List<IReadOnlyList<Vec2>>();
                        foreach (JsonElement loop in f.EnumerateArray())
                        {
                            loops.Add(loop.EnumerateArray().Select(p => new Vec2(p[0].GetDouble() / 1000.0, p[1].GetDouble() / 1000.0)).ToList());
                        }

                        faces.Add(new TrafficSignFace(loops));
                    }

                    layers.Add(new TrafficSignLayer((byte)rgb[0], (byte)rgb[1], (byte)rgb[2], faces));
                }

                signs.Add(new TrafficSign
                {
                    Id = s.GetProperty("id").GetString() ?? string.Empty,
                    Name = s.GetProperty("name").GetString() ?? string.Empty,
                    Group = s.GetProperty("group").GetString() ?? string.Empty,
                    Height = s.GetProperty("height").GetDouble(),
                    Left = face.GetProperty("left").GetDouble() / 1000.0,
                    Right = face.GetProperty("right").GetDouble() / 1000.0,
                    Bottom = face.GetProperty("bottom").GetDouble() / 1000.0,
                    Top = face.GetProperty("top").GetDouble() / 1000.0,
                    Layers = layers,
                });
            }

            return new Catalogue(groups, signs);
        }

        public sealed class Catalogue
        {
            public Catalogue(List<(string, string)> groups, List<TrafficSign> signs)
            {
                Groups = groups;
                Signs = signs;
                ById = signs.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            }

            public IReadOnlyList<(string Id, string Name)> Groups { get; }

            public IReadOnlyList<TrafficSign> Signs { get; }

            internal Dictionary<string, TrafficSign> ById { get; }
        }
    }
}
