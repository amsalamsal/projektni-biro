using System;
using System.Collections.Generic;
using System.Linq;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Layout;
using Xunit;

namespace SiteDesignPro.Core.Tests
{
    /// <summary>Automatic filling of a parking area: most bays, all inside, none overlapping, the legal accessible share.</summary>
    public class ParkingLotFillTests
    {
        private static List<Vec2> Rect(double w, double h, double angle = 0, double ox = 0, double oy = 0) =>
            new[] { new Vec2(0, 0), new Vec2(w, 0), new Vec2(w, h), new Vec2(0, h) }.Select(p => p.Rotate(angle) + new Vec2(ox, oy)).ToList();

        /// <summary>The four corners of every bay of the result (perpendicular rows).</summary>
        private static List<Vec2[]> Corners(ParkingFillResult r, string kind = ParkingRows.Perpendicular)
        {
            var list = new List<Vec2[]>();
            foreach (ParkingFillRow row in r.Rows)
            {
                foreach (ParkingRowBay bay in ParkingRows.Bays(row.Start, row.Along, row.AisleSide, kind, row.Count, row.Accessible, row.FirstNumber))
                {
                    Vec2 x = new Vec2(Math.Cos(bay.Rotation), Math.Sin(bay.Rotation)) * bay.RowDir, y = new Vec2(-Math.Sin(bay.Rotation), Math.Cos(bay.Rotation));
                    double h = bay.Width / 2;
                    Vec2 p0 = bay.Position - (x * h), p1 = bay.Position + (x * h);
                    list.Add(new[] { p0, p1, p1 + (y * bay.Depth), p0 + (y * bay.Depth) });
                }
            }

            return list;
        }

        /// <summary>The corners of the bays pulled a hair towards the bay centre (a corner on the boundary is inside).</summary>
        private static IEnumerable<Vec2> Points(ParkingFillResult r) =>
            Corners(r).SelectMany(bay => bay.Select(p => p + ((Centre(bay) - p) * 0.001)));

        private static bool Inside(Vec2 p, IReadOnlyList<Vec2> poly) => GeometryMath.PointInPolygon(p, poly);

        [Fact]
        public void ARectangleIsFilledWithRowsAndAisles()
        {
            ParkingFillResult r = ParkingLotFill.Fill(Rect(50, 30), new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions { Direction = 0 });

            // 30 m deep: row 5 + aisle 6 + two rows 10 = 21 m (a fourth row would need another aisle); 50 m = 20 bays a row
            Assert.Equal(3, r.Rows.Count);
            Assert.Equal(3, r.Accessible); // 5 % of 60, rounded up
            Assert.InRange(r.Total, 56, 60);
            Assert.Contains(r.Aisles, a => a.Length == 4);
            List<Vec2> rect = Rect(50, 30);
            Assert.All(Points(r), p => Assert.True(Inside(p, rect), "bay outside the area: " + p));
        }

        [Fact]
        public void TheDirectionIsFoundAndBaysDoNotOverlap()
        {
            double angle = 30 * Math.PI / 180;
            List<Vec2> rotated = Rect(50, 30, angle, 100, 200);
            ParkingFillResult r = ParkingLotFill.Fill(rotated, new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions());
            ParkingFillResult straight = ParkingLotFill.Fill(Rect(50, 30), new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions());
            Assert.True(straight.Total >= 66, "rows across the short side give more bays: " + straight.Total);
            Assert.Equal(straight.Total, r.Total);
            List<Vec2[]> bays = Corners(r);
            Assert.All(Points(r), p => Assert.True(Inside(p, rotated)));
            for (int i = 0; i < bays.Count; i++)
            {
                for (int j = i + 1; j < bays.Count; j++)
                {
                    Vec2[] a = bays[i].Select(p => p + ((Centre(bays[i]) - p) * 0.01)).ToArray(); // shared lines are fine
                    Vec2[] b = bays[j].Select(p => p + ((Centre(bays[j]) - p) * 0.01)).ToArray();
                    Assert.False(GeometryMath.PolygonsOverlap(a, b), "bays " + i + " and " + j + " overlap");
                }
            }
        }

        [Fact]
        public void AnObstacleTakesBaysAway()
        {
            var obstacle = new List<IReadOnlyList<Vec2>> { Rect(6, 6, 0, 22, 12) };
            ParkingFillResult free = ParkingLotFill.Fill(Rect(50, 30), new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions { Direction = 0 });
            ParkingFillResult r = ParkingLotFill.Fill(Rect(50, 30), obstacle, new ParkingFillOptions { Direction = 0 });
            Assert.True(r.Total < free.Total);
            Assert.True(r.Total > 0);
            foreach (Vec2[] bay in Corners(r))
            {
                Vec2[] shrunk = bay.Select(p => p + ((Centre(bay) - p) * 0.01)).ToArray();
                Assert.False(GeometryMath.PolygonsOverlap(shrunk, obstacle[0]), "a bay on the obstacle");
            }
        }

        [Fact]
        public void AnLShapedAreaKeepsEveryBayInside()
        {
            var l = new List<Vec2> { new Vec2(0, 0), new Vec2(60, 0), new Vec2(60, 20), new Vec2(25, 20), new Vec2(25, 50), new Vec2(0, 50) };
            ParkingFillResult r = ParkingLotFill.Fill(l, new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions());
            Assert.True(r.Total >= 30, "only " + r.Total);
            Assert.All(Points(r), p => Assert.True(Inside(p, l), "bay outside the L: " + p));
        }

        [Fact]
        public void AccessibleBaysAreNearTheEntranceAndNumbersRunOn()
        {
            var o = new ParkingFillOptions { Direction = 0, Entrance = new Vec2(50, 30) };
            ParkingFillResult r = ParkingLotFill.Fill(Rect(50, 30), new List<IReadOnlyList<Vec2>>(), o, 15);
            ParkingFillRow first = r.Rows.First(x => x.Accessible > 0);
            Assert.True(first.Start.X > 40, "accessible bays should start at the end near the entrance, not at " + first.Start);
            Assert.Equal(r.Rows.Max(x => x.Start.Y), r.Rows.Where(x => x.Accessible > 0).Max(x => x.Start.Y)); // the row nearest to it
            Assert.Equal(15, r.Rows[0].FirstNumber);
            var numbers = r.Rows.SelectMany(x => ParkingRows.Bays(x.Start, x.Along, x.AisleSide, ParkingRows.Perpendicular, x.Count, x.Accessible, x.FirstNumber))
                .Where(b => !b.Accessible).Select(b => int.Parse(b.Number, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(Enumerable.Range(15, numbers.Count), numbers.OrderBy(n => n));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(20, 1)]
        [InlineData(21, 2)]
        [InlineData(60, 3)]
        [InlineData(0, 0)]
        public void TheAccessibleShareIsRoundedUp(int total, int expected) =>
            Assert.Equal(expected, ParkingLotFill.AccessibleNeeded(total, new ParkingFillOptions()));

        [Fact]
        public void AngledAndParallelRowsFillToo()
        {
            foreach ((string kind, double aisle) in new[] { (ParkingRows.Angled, 4.0), (ParkingRows.Parallel, 3.5) })
            {
                ParkingFillResult r = ParkingLotFill.Fill(Rect(50, 30), new List<IReadOnlyList<Vec2>>(), new ParkingFillOptions { Kind = kind, Aisle = aisle, Direction = 0 });
                Assert.True(r.Total > 10, kind + ": " + r.Total);
                Assert.Equal(0, r.Accessible);
                Assert.All(r.Rows, row => Assert.True(row.Length <= 50 + 1e-6));
            }
        }

        private static Vec2 Centre(Vec2[] p) => new Vec2(p.Average(v => v.X), p.Average(v => v.Y));
    }
}
