using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Symbols;
using SiteDesignPro.Core.Units;

namespace SiteDesignPro.AutoCAD.Drawing
{
    /// <summary>
    /// Turns Core symbol drawings (metres) into block definitions in drawing units. Blocks are named by the
    /// symbol hash, so equal parameters share one definition. Block contents are on layer 0 with ByBlock colour
    /// and linetype, so references display with their element layer's properties.
    /// </summary>
    internal static class SymbolBlocks
    {
        public static ObjectId Ensure(Database db, Transaction tr, SymbolDrawing symbol, UnitScale scale)
        {
            string name = symbol.BlockName(UnitConversion.Code(scale.DrawingUnit));
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(name))
            {
                return bt[name];
            }

            bt.UpgradeOpen();
            var btr = new BlockTableRecord { Name = name, Origin = Point3d.Origin, Comments = "Site Design Pro symbol (" + symbol.Symbol + ")" };
            ObjectId id = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);
            double k = scale.DrawingUnitsPerMeter;
            foreach (SymbolPrimitive p in symbol.Items)
            {
                if (p is SymRegion region)
                {
                    AddRegion(btr, tr, region, k);
                    continue;
                }

                foreach (Entity e in Create(p, k))
                {
                    e.Layer = "0";
                    e.ColorIndex = p.Color != 0 ? p.Color : 0; // ByBlock unless the symbol sets a colour
                    e.Linetype = "BYBLOCK";
                    e.LineWeight = LineWeight.ByBlock;
                    btr.AppendEntity(e);
                    tr.AddNewlyCreatedDBObject(e, true);
                    if (e is Hatch h)
                    {
                        FillHatch(h, (SymFill)p, k);
                    }
                    else if (e is DBText text)
                    {
                        text.AdjustAlignment(db);
                    }
                }
            }

            return id;
        }

        private static Point2d P(Vec2 v, double k) => new Point2d(v.X * k, v.Y * k);

        private static Point3d P3(Vec2 v, double k) => new Point3d(v.X * k, v.Y * k, 0);

        private static IEnumerable<Entity> Create(SymbolPrimitive p, double k)
        {
            switch (p)
            {
                case SymLine l:
                    yield return new Line(P3(l.A, k), P3(l.B, k));
                    break;
                case SymCircle c:
                    yield return new Circle(P3(c.Center, k), Vector3d.ZAxis, c.Radius * k);
                    break;
                case SymArc a:
                    yield return new Arc(P3(a.Center, k), a.Radius * k, a.StartAngle, a.EndAngle);
                    break;
                case SymPolyline pl:
                    {
                        var poly = new Polyline();
                        for (int i = 0; i < pl.Points.Count; i++)
                        {
                            double bulge = pl.Bulges != null && i < pl.Bulges.Count ? pl.Bulges[i] : 0;
                            poly.AddVertexAt(i, P(pl.Points[i], k), bulge, pl.Width * k, pl.Width * k);
                        }

                        poly.Closed = pl.Closed;
                        yield return poly;
                        break;
                    }

                case SymFill:
                    yield return new Hatch();
                    break;
                case SymText t:
                    yield return new DBText
                    {
                        TextString = t.Text,
                        Height = t.Height * k,
                        HorizontalMode = TextHorizontalMode.TextCenter,
                        VerticalMode = TextVerticalMode.TextVerticalMid,
                        AlignmentPoint = P3(t.Position, k),
                        Position = P3(t.Position, k),
                        Rotation = t.Rotation,
                    };
                    break;
            }
        }

        /// <summary>
        /// A coloured region as a solid hatch (nested loops alternate). A region AutoCAD will not hatch as a whole is
        /// tried loop by loop, and a loop it still refuses is left out, so one odd face never loses the whole symbol.
        /// </summary>
        private static void AddRegion(BlockTableRecord btr, Transaction tr, SymRegion region, double k)
        {
            if (!TryHatch(btr, tr, region, region.Loops, k))
            {
                foreach (IReadOnlyList<Vec2> loop in region.Loops)
                {
                    TryHatch(btr, tr, region, new[] { loop }, k);
                }
            }
        }

        private static bool TryHatch(BlockTableRecord btr, Transaction tr, SymRegion region, IEnumerable<IReadOnlyList<Vec2>> loops, double k)
        {
            var h = new Hatch { Layer = "0", Linetype = "BYBLOCK", LineWeight = LineWeight.ByBlock };
            h.Color = Autodesk.AutoCAD.Colors.Color.FromRgb(region.R, region.G, region.B);
            btr.AppendEntity(h);
            tr.AddNewlyCreatedDBObject(h, true);
            try
            {
                h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                h.HatchStyle = HatchStyle.Normal;
                int n = 0;
                foreach (IReadOnlyList<Vec2> loop in loops)
                {
                    if (loop.Count < 3)
                    {
                        continue;
                    }

                    var pts = new Point2dCollection(loop.Select(v => P(v, k)).Concat(new[] { P(loop[0], k) }).ToArray());
                    h.AppendLoop(HatchLoopTypes.Default, pts, new DoubleCollection(new double[pts.Count]));
                    n++;
                }

                if (n == 0)
                {
                    h.Erase();
                    return true;
                }

                h.EvaluateHatch(true);
                return true;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                h.Erase();
                return false;
            }
        }

        private static void FillHatch(Hatch h, SymFill fill, double k)
        {
            h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            var pts = new Point2dCollection(fill.Points.Select(v => P(v, k)).Concat(new[] { P(fill.Points[0], k) }).ToArray());
            var bulges = new DoubleCollection(Enumerable.Repeat(0.0, pts.Count).ToArray());
            h.AppendLoop(HatchLoopTypes.External, pts, bulges);
            h.EvaluateHatch(true);
        }
    }
}
