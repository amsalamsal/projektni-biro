using System;
using System.Collections.Generic;
using System.Linq;
using SiteDesignPro.Core.Geometry;

namespace SiteDesignPro.Core.Layout
{
    /// <summary>What the automatic filling of a parking area should do.</summary>
    public sealed class ParkingFillOptions
    {
        /// <summary><see cref="ParkingRows.Perpendicular"/>, <see cref="ParkingRows.Angled"/> or <see cref="ParkingRows.Parallel"/>.</summary>
        public string Kind { get; set; } = ParkingRows.Perpendicular;

        /// <summary>Width of a driving aisle (m): 6,00 for two-way traffic between perpendicular bays.</summary>
        public double Aisle { get; set; } = 6.0;

        /// <summary>Share of the bays for persons with disabilities (%), rounded up.</summary>
        public double AccessiblePercent { get; set; } = 5.0;

        /// <summary>At least this many accessible bays (when there is a bay at all).</summary>
        public int AccessibleMin { get; set; } = 1;

        /// <summary>Distance kept from the boundary and the obstacles (m).</summary>
        public double Margin { get; set; }

        /// <summary>Direction of the rows (radians); null tries the directions of all edges of the boundary.</summary>
        public double? Direction { get; set; }

        /// <summary>Where the accessible bays should be (the entrance); null puts them at the start of the first rows.</summary>
        public Vec2? Entrance { get; set; }

        /// <summary>Fewer bays than this in a piece of a row are left out (a lonely bay at a corner is not worth it).</summary>
        public int MinRowCount { get; set; } = 2;
    }

    /// <summary>One row of the result, ready for <see cref="ParkingRows.Bays"/> / <see cref="ParkingRows.Elements"/>.</summary>
    public sealed class ParkingFillRow
    {
        public Vec2 Start { get; set; }

        public Vec2 Along { get; set; }

        public Vec2 AisleSide { get; set; }

        public int Count { get; set; }

        public int Accessible { get; set; }

        public int FirstNumber { get; set; }

        public double Length { get; set; }
    }

    /// <summary>The filled parking: rows, aisles (as rectangles, for the preview and the drawing) and the counts.</summary>
    public sealed class ParkingFillResult
    {
        public List<ParkingFillRow> Rows { get; } = new List<ParkingFillRow>();

        public List<Vec2[]> Aisles { get; } = new List<Vec2[]>();

        public double Direction { get; set; }

        public int Total => Rows.Sum(r => r.Count);

        public int Accessible => Rows.Sum(r => r.Accessible);
    }

    /// <summary>
    /// Fills a parking area with as many bays as fit: rows parallel to one direction, a driving aisle between every two
    /// rows (single row, aisle, two rows back to back, aisle, …), only whole bays inside the boundary and away from the
    /// obstacles, each row next to its aisle. All edge directions of the boundary and many shifts of the pattern are
    /// tried and the one with the most bays wins. Then the accessible bays (the legal share, at least one) go to the
    /// rows nearest to the entrance, before bay no. 1 as in the project standard, and the rest are numbered row by row.
    /// Units: metres.
    /// </summary>
    public static class ParkingLotFill
    {
        private const double Eps = 1e-7;

        public static int AccessibleNeeded(int total, ParkingFillOptions o) =>
            total <= 0 ? 0 : Math.Min(total, Math.Max(o.AccessibleMin, (int)Math.Ceiling((total * o.AccessiblePercent / 100.0) - 1e-9)));

        public static ParkingFillResult Fill(IReadOnlyList<Vec2> boundary, IReadOnlyList<IReadOnlyList<Vec2>> obstacles, ParkingFillOptions o, int firstNumber = 1)
        {
            if (boundary.Count < 3)
            {
                throw new ArgumentException("Granica parkinga treba bar tri tačke.", nameof(boundary));
            }

            IEnumerable<double> directions = o.Direction.HasValue ? new[] { o.Direction.Value } : EdgeDirections(boundary);
            Layout? best = null;
            foreach (double dir in directions)
            {
                Layout? l = Best(boundary, obstacles, o, dir);
                if (l != null && (best == null || l.Count > best.Count))
                {
                    best = l;
                }
            }

            var result = new ParkingFillResult { Direction = best?.Direction ?? o.Direction ?? 0 };
            if (best == null)
            {
                return result;
            }

            Finish(best, o, firstNumber, result);
            return result;
        }

        /// <summary>The directions of the edges (mod 180°, near-duplicates removed), longest edges first.</summary>
        private static IEnumerable<double> EdgeDirections(IReadOnlyList<Vec2> b)
        {
            var dirs = new List<(double Angle, double Len)>();
            for (int i = 0; i < b.Count; i++)
            {
                Vec2 d = b[(i + 1) % b.Count] - b[i];
                if (d.Length < 0.5)
                {
                    continue;
                }

                double a = Math.Atan2(d.Y, d.X);
                a = ((a % Math.PI) + Math.PI) % Math.PI;
                dirs.Add((a, d.Length));
            }

            var chosen = new List<double>();
            foreach ((double a, double _) in dirs.OrderByDescending(x => x.Len))
            {
                if (chosen.All(c => Math.Min(Math.Abs(c - a), Math.PI - Math.Abs(c - a)) > 1.0 * Math.PI / 180))
                {
                    chosen.Add(a);
                }

                if (chosen.Count == 12)
                {
                    break;
                }
            }

            return chosen.Count > 0 ? chosen : new List<double> { 0 };
        }

        private sealed class Piece
        {
            public double Y;
            public bool AisleAbove;
            public double X0, X1;
            public int Count;
            public int Accessible;
        }

        private sealed class Layout
        {
            public double Direction;
            public List<Piece> Pieces = new List<Piece>();
            public List<(double Y0, double Y1, double X0, double X1)> Aisles = new List<(double, double, double, double)>();

            public int Count => Pieces.Sum(p => p.Count);
        }

        private static Layout? Best(IReadOnlyList<Vec2> boundary, IReadOnlyList<IReadOnlyList<Vec2>> obstacles, ParkingFillOptions o, double dir)
        {
            List<Vec2> poly = boundary.Select(p => p.Rotate(-dir)).ToList();
            List<List<Vec2>> holes = obstacles.Select(h => h.Select(p => p.Rotate(-dir)).ToList()).ToList();
            (double w, double depth) = ParkingRows.Size(o.Kind);
            double aisle = o.Aisle;
            double period = (2 * depth) + aisle;
            double ymin = poly.Min(p => p.Y), ymax = poly.Max(p => p.Y);
            Layout? best = null;
            const double step = 0.25;
            for (double shift = 0; shift < period - 1e-9; shift += step)
            {
                var l = new Layout { Direction = dir };
                // the pattern: row (aisle above), aisle, row (aisle below), row (aisle above), aisle, row (aisle below), …
                double y = ymin + shift - period;
                while (y < ymax)
                {
                    double rowA = y, aisleY = y + depth, rowB = y + depth + aisle;
                    List<(double, double)> aisleFree = Free(poly, holes, aisleY, aisleY + aisle, o.Margin);
                    if (aisleFree.Count > 0)
                    {
                        bool used = false;
                        used |= Place(l, poly, holes, rowA, true, aisleFree, o, w, depth);
                        used |= Place(l, poly, holes, rowB, false, aisleFree, o, w, depth);
                        if (used)
                        {
                            foreach ((double a, double b) in aisleFree)
                            {
                                l.Aisles.Add((aisleY, aisleY + aisle, a, b));
                            }
                        }
                    }

                    y += period;
                }

                if (best == null || l.Count > best.Count)
                {
                    best = l;
                }
            }

            return best != null && best.Count > 0 ? best : null;
        }

        /// <summary>The pieces of one row strip that are free and next to the free part of the aisle.</summary>
        private static bool Place(Layout l, List<Vec2> poly, List<List<Vec2>> holes, double y, bool aisleAbove, List<(double, double)> aisleFree, ParkingFillOptions o, double w, double depth)
        {
            List<(double, double)> free = Intersect(Free(poly, holes, y, y + depth, o.Margin), aisleFree);
            bool any = false;
            foreach ((double x0, double x1) in free)
            {
                int n = Fit(o.Kind, x1 - x0, 0);
                if (n < Math.Max(1, o.MinRowCount))
                {
                    continue;
                }

                l.Pieces.Add(new Piece { Y = y, AisleAbove = aisleAbove, X0 = x0, X1 = x1, Count = n });
                any = true;
            }

            return any;
        }

        /// <summary>How many bays (with <paramref name="accessible"/> of them accessible) fit in a row of this length.</summary>
        public static int Fit(string kind, double length, int accessible)
        {
            int n = 0;
            while (ParkingRows.Length(kind, n + 1, Math.Min(accessible, n + 1)) <= length + 1e-9)
            {
                n++;
                if (n > 10000)
                {
                    break;
                }
            }

            return n;
        }

        private static void Finish(Layout best, ParkingFillOptions o, int firstNumber, ParkingFillResult result)
        {
            double dir = best.Direction;
            int total = best.Count;
            int need = o.Kind == ParkingRows.Perpendicular ? AccessibleNeeded(total, o) : 0;
            Vec2? entrance = o.Entrance?.Rotate(-dir);

            // the accessible bays: in the pieces nearest to the entrance, at the end of the piece nearest to it
            IEnumerable<Piece> byDistance = entrance.HasValue
                ? best.Pieces.OrderBy(p => Distance(p, entrance.Value, o.Kind))
                : best.Pieces.OrderBy(p => p.Y).ThenBy(p => p.X0);
            foreach (Piece p in byDistance)
            {
                if (need <= 0)
                {
                    break;
                }

                double len = p.X1 - p.X0;
                for (int k = Math.Min(need, p.Count); k >= 1; k--)
                {
                    int n = Fit(o.Kind, len, k);
                    if (n >= k && n >= 1)
                    {
                        p.Accessible = k;
                        p.Count = n;
                        need -= k;
                        break;
                    }
                }
            }

            int number = firstNumber;
            foreach (Piece p in best.Pieces.OrderBy(x => x.Y).ThenBy(x => x.X0))
            {
                // the row starts at the end nearest to the entrance (the accessible bays are before no. 1)
                bool fromRight = entrance.HasValue && Math.Abs(entrance.Value.X - p.X1) < Math.Abs(entrance.Value.X - p.X0);
                double length = ParkingRows.Length(o.Kind, p.Count, p.Accessible);
                double kerb = p.AisleAbove ? p.Y : p.Y + ParkingRows.Size(o.Kind).Depth;
                double toAisle = p.AisleAbove ? 1 : -1;
                double pad = ((p.X1 - p.X0) - length) / 2; // centred in its piece
                double sx = fromRight ? p.X1 - pad : p.X0 + pad;
                double ex = fromRight ? sx - 1 : sx + 1;
                var row = new ParkingFillRow
                {
                    Start = new Vec2(sx, kerb).Rotate(dir),
                    Along = new Vec2(ex, kerb).Rotate(dir),
                    AisleSide = new Vec2(sx, kerb + toAisle).Rotate(dir),
                    Count = p.Count,
                    Accessible = p.Accessible,
                    FirstNumber = number,
                    Length = length,
                };
                number += p.Count - p.Accessible;
                result.Rows.Add(row);
            }

            foreach ((double y0, double y1, double x0, double x1) in best.Aisles)
            {
                result.Aisles.Add(new[] { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) }.Select(v => v.Rotate(dir)).ToArray());
            }
        }

        private static double Distance(Piece p, Vec2 e, string kind)
        {
            double depth = ParkingRows.Size(kind).Depth;
            double cx = Math.Max(p.X0, Math.Min(p.X1, e.X)), cy = Math.Max(p.Y, Math.Min(p.Y + depth, e.Y));
            return new Vec2(cx, cy).DistanceTo(e);
        }

        /// <summary>
        /// The x-intervals where the whole strip y0..y1 is inside the boundary (shrunk by the margin) and clear of the
        /// obstacles (grown by the margin).
        /// </summary>
        public static List<(double, double)> Free(IReadOnlyList<Vec2> poly, IReadOnlyList<IReadOnlyList<Vec2>> holes, double y0, double y1, double margin)
        {
            double a = y0 - margin, b = y1 + margin;
            var ys = new List<double> { a + Eps, b - Eps };
            foreach (Vec2 v in poly)
            {
                if (v.Y > a && v.Y < b)
                {
                    ys.Add(v.Y - Eps);
                    ys.Add(v.Y + Eps);
                }
            }

            List<(double, double)>? inside = null;
            foreach (double y in ys)
            {
                List<(double, double)> s = Scan(poly, y);
                inside = inside == null ? s : Intersect(inside, s);
                if (inside.Count == 0)
                {
                    return inside;
                }
            }

            List<(double, double)> result = inside!.Select(i => (i.Item1 + margin, i.Item2 - margin)).Where(i => i.Item2 - i.Item1 > Eps).ToList();
            foreach (IReadOnlyList<Vec2> h in holes)
            {
                (double, double)? span = Span(h, a, b);
                if (span.HasValue)
                {
                    result = Subtract(result, (span.Value.Item1 - margin, span.Value.Item2 + margin));
                }
            }

            return result;
        }

        /// <summary>The x-intervals inside the polygon on the horizontal line y (even-odd).</summary>
        private static List<(double, double)> Scan(IReadOnlyList<Vec2> poly, double y)
        {
            var xs = new List<double>();
            for (int i = 0; i < poly.Count; i++)
            {
                Vec2 p = poly[i], q = poly[(i + 1) % poly.Count];
                if ((p.Y > y) != (q.Y > y))
                {
                    xs.Add(p.X + ((y - p.Y) / (q.Y - p.Y) * (q.X - p.X)));
                }
            }

            xs.Sort();
            var r = new List<(double, double)>();
            for (int i = 0; i + 1 < xs.Count; i += 2)
            {
                r.Add((xs[i], xs[i + 1]));
            }

            return r;
        }

        /// <summary>The x-extent of the part of a polygon between y0 and y1 (null when it does not reach the strip).</summary>
        private static (double, double)? Span(IReadOnlyList<Vec2> h, double y0, double y1)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            for (int i = 0; i < h.Count; i++)
            {
                Vec2 p = h[i], q = h[(i + 1) % h.Count];
                double pa = Math.Min(p.Y, q.Y), pb = Math.Max(p.Y, q.Y);
                double c0 = Math.Max(pa, y0), c1 = Math.Min(pb, y1);
                if (c0 > c1)
                {
                    continue;
                }

                foreach (double y in new[] { c0, c1 })
                {
                    double x = Math.Abs(q.Y - p.Y) < 1e-12 ? p.X : p.X + ((y - p.Y) / (q.Y - p.Y) * (q.X - p.X));
                    lo = Math.Min(lo, x);
                    hi = Math.Max(hi, x);
                    if (Math.Abs(q.Y - p.Y) < 1e-12)
                    {
                        lo = Math.Min(lo, q.X);
                        hi = Math.Max(hi, q.X);
                    }
                }
            }

            return lo <= hi ? (lo, hi) : ((double, double)?)null;
        }

        private static List<(double, double)> Intersect(List<(double, double)> a, List<(double, double)> b)
        {
            var r = new List<(double, double)>();
            foreach ((double a0, double a1) in a)
            {
                foreach ((double b0, double b1) in b)
                {
                    double lo = Math.Max(a0, b0), hi = Math.Min(a1, b1);
                    if (hi - lo > Eps)
                    {
                        r.Add((lo, hi));
                    }
                }
            }

            return r.OrderBy(i => i.Item1).ToList();
        }

        private static List<(double, double)> Subtract(List<(double, double)> a, (double, double) cut)
        {
            var r = new List<(double, double)>();
            foreach ((double a0, double a1) in a)
            {
                if (cut.Item2 <= a0 || cut.Item1 >= a1)
                {
                    r.Add((a0, a1));
                    continue;
                }

                if (cut.Item1 - a0 > Eps)
                {
                    r.Add((a0, cut.Item1));
                }

                if (a1 - cut.Item2 > Eps)
                {
                    r.Add((cut.Item2, a1));
                }
            }

            return r;
        }
    }
}
