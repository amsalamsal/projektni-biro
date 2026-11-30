using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SiteDesignPro.AutoCAD.Data;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Layout;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Text;

namespace SiteDesignPro.AutoCAD.Commands
{
    /// <summary>
    /// PARKING MJESTA U NIZU (ribbon panel "Parking mjesta"): perpendicular, parallel and 45° rows drawn as in the
    /// project standard – numbers, the lines with T heads and hooks, the hatched area and kerb ramp of an accessible
    /// bay (always before bay 1), the hatched triangle and the 45° of an angled row and the arrows in the aisle. No
    /// dimensions. Each bay is a parking bay element (counted, labelled and exported to SketchUp like any other).
    /// Used again, the command asks whether the numbers go on or start from 1.
    /// </summary>
    public sealed class ParkingCommands
    {
        [CommandMethod("SITEDESIGNPRO", "SDPPARKINGOKOMITO", CommandFlags.Modal)]
        public void Perpendicular() => Row(ParkingRows.Perpendicular, "SDPPARKINGOKOMITO");

        [CommandMethod("SITEDESIGNPRO", "SDPPARKINGPARALELNO", CommandFlags.Modal)]
        public void Parallel() => Row(ParkingRows.Parallel, "SDPPARKINGPARALELNO");

        [CommandMethod("SITEDESIGNPRO", "SDPPARKINGUGAO", CommandFlags.Modal)]
        public void Angled() => Row(ParkingRows.Angled, "SDPPARKINGUGAO");

        private static string Title(string kind) => kind == ParkingRows.Parallel ? "paralelno" : kind == ParkingRows.Angled ? "pod uglom 45°" : "okomito";

        private static void Row(string kind, string command) => CommandContext.RunMajor(command, "Parking mjesta u nizu (" + command + ")", ctx =>
        {
            double k = ctx.K;
            (double w, double depth) = ParkingRows.Size(kind);
            // numbering: on, or from 1 again
            List<SiteElement> existing = ctx.ExistingElements();
            int last = LastNumber(existing);
            bool perpendicular = kind == ParkingRows.Perpendicular;
            var form = new Form("Parking mjesta u nizu – " + Title(kind), "parking-" + kind,
                "Mjesta " + Bs.Num(w, 2) + " × " + Bs.Num(depth, 2) + " m" +
                (perpendicular ? "; mjesto za osobe s invaliditetom 2,50 m + šrafura 1,40 m i rampa za trotoar, uvijek ispred broja 1." : ", prolaz 3,00 m sa strelicom smjera.") +
                " Nakon „U redu“ kliknete početak niza na ivici trotoara, smjer niza i stranu prolaza.");
            form.Integer("count", "Broj parking mjesta u nizu", 5, 1, 500);
            if (perpendicular)
            {
                form.Integer("accessible", "Od toga za osobe s invaliditetom", 1, 0, 500, "0 = nema. Uvijek su na početku niza, ispred broja 1.");
            }

            if (last > 0)
            {
                form.Choice("numbering", "Numeracija (u crtežu su mjesta do broja " + last + ")", new[] { "Next|Nastavi od " + (last + 1), "One|Od 1" }, "Next");
                form.Field("numbering").Remember = false;
            }

            form.Summary = v => "Dužina niza: " + Bs.Num(ParkingRows.Length(kind, v.Integer("count"), perpendicular ? Math.Min(v.Integer("count"), v.Integer("accessible")) : 0), 2) + " m.";
            form.Check = v => perpendicular && v.Integer("accessible") > v.Integer("count") ? "Mjesta za osobe s invaliditetom ne može biti više od broja mjesta u nizu." : null;
            FormValues fv = ctx.Ask(form);
            int count = fv.Integer("count");
            int accessible = perpendicular ? Math.Min(count, fv.Integer("accessible")) : 0;
            int first = last > 0 && count > accessible && fv.Choice("numbering") == "Next" ? last + 1 : 1;

            Point3d a = ctx.Point("Početak niza na ivici trotoara / granici (strana suprotna prolazu)")!.Value;
            Vec2 M(Point3d p) => new Vec2(p.X / k, p.Y / k);
            double length = ParkingRows.Length(kind, count, accessible);
            Point3d b = ctx.PointPreview("Smjer niza (dužina " + Bs.Num(length, 2) + " m)", a, false, cur =>
            {
                Vec2 dir = M(cur) - M(a);
                if (dir.Length < 0.01)
                {
                    return new List<PreviewShape>();
                }

                Vec2 u = dir.Normalized();
                return new List<PreviewShape> { Shape(k, 7, false, M(a), M(a) + (u * length)) };
            })!.Value;
            if (M(b).DistanceTo(M(a)) < 0.01)
            {
                ctx.Write("Smjer niza nije zadan.");
                return;
            }

            Point3d side = ctx.PointPreview("Strana prolaza (kliknite na strani gdje je kolovoz/prolaz)", b, false, cur => Outline(k, M(a), M(b), M(cur), kind, count, accessible))!.Value;

            int arrowCount = Draw(ctx, kind, M(a), M(b), M(side), count, accessible, first, a.Z, existing);

            int numbered = count - accessible;
            ctx.Write("Napravljeno: " + count + " parking mjesta " + Title(kind) +
                      (accessible > 0 ? " (" + accessible + " za osobe s invaliditetom)" : string.Empty) +
                      (numbered > 0 ? ", brojevi " + first + "–" + (first + numbered - 1) : string.Empty) +
                      (arrowCount > 0 ? ", strelica u prolazu: " + arrowCount : string.Empty) +
                      ", dužina niza " + Bs.Num(length, 2) + " m.");
        });

        /// <summary>Creates the bays of one row and the arrows in its aisle (metres in, drawing units out); the number of arrows.</summary>
        private static int Draw(CommandContext ctx, string kind, Vec2 start, Vec2 along, Vec2 side, int count, int accessible, int first, double z, List<SiteElement> existing)
        {
            double k = ctx.K;
            ElementCatalog cat = ctx.Catalog;
            ElementType normal = cat.RequireType("road.parking_bay");
            ElementType disabled = cat.FindType("road.parking_bay_accessible") ?? normal;
            foreach (ParkingRowBay bay in ParkingRows.Bays(start, along, side, kind, count, accessible, first))
            {
                ElementType type = bay.Accessible ? disabled : normal;
                SiteElement e = ctx.NewElement(type, new PointGeometry(new Vec3(bay.Position.X * k, bay.Position.Y * k, z), bay.Rotation), existing);
                ParameterSet p = e.Parameters;
                p["layout"] = ParamValue.Of(kind);
                p["width"] = ParamValue.Of(bay.Width);
                p["length"] = ParamValue.Of(bay.Depth);
                p["lineWidth"] = ParamValue.Of(Core.Symbols.ParkingSymbols.LineWidth);
                p["rowDir"] = ParamValue.Of((double)bay.RowDir);
                p["rowStart"] = ParamValue.Of(bay.First);
                p["rowEnd"] = ParamValue.Of(bay.Last);
                p["accessible"] = ParamValue.Of(bay.Accessible);
                p["hatchWidth"] = ParamValue.Of(bay.Hatch);
                p["bayNumber"] = ParamValue.Of(bay.Number);
                p["markingMaterial"] = ParamValue.Of(bay.Accessible ? "line_paint_yellow" : "line_paint_white");
                e.Name = bay.Accessible ? "Parking mjesto za osobe s invaliditetom" : "Parking mjesto " + bay.Number;
                ctx.Svc.Create(e);
                existing.Add(e);
            }

            // arrows in the aisle (parallel and 45°)
            ElementType? arrowType = cat.FindType("road.arrow");
            if (arrowType == null)
            {
                return 0;
            }

            List<ParkingArrow> arrows = ParkingRows.Arrows(start, along, side, kind, count);
            double arrowLength = ParkingRows.ArrowSize(kind, count);
            foreach (ParkingArrow ar in arrows)
            {
                SiteElement e = ctx.NewElement(arrowType, new PointGeometry(new Vec3(ar.Position.X * k, ar.Position.Y * k, z), ar.Rotation), existing);
                e.Parameters["length"] = ParamValue.Of(arrowLength);
                e.Parameters["width"] = ParamValue.Of(ParkingRows.ArrowWidth);
                e.Parameters["shaftWidth"] = ParamValue.Of(ParkingRows.ArrowShaft);
                e.Name = "Strelica smjera na parkingu";
                ctx.Svc.Create(e);
                existing.Add(e);
            }

            return arrows.Count;
        }

        private static double SegmentDistance(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 d = b - a;
            double t = d.Dot(d) < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (p - a).Dot(d) / d.Dot(d)));
            return p.DistanceTo(a + (d * t));
        }

        /// <summary>The highest bay number in the drawing (0 = none).</summary>
        private static int LastNumber(List<SiteElement> existing) =>
            existing.Where(e => e.TypeId.StartsWith("road.parking_bay", StringComparison.Ordinal) && e.Parameters.Contains("bayNumber"))
                .Select(e => int.TryParse(e.Parameters.Text("bayNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0)
                .DefaultIfEmpty(0).Max();

        /// <summary>
        /// PARKING NA POVRŠINI: a closed boundary filled automatically with as many bays as fit – rows with driving
        /// aisles, the legal share of accessible bays near the entrance, numbering on from the drawing – away from the
        /// obstacles picked (islands, buildings, trees).
        /// </summary>
        [CommandMethod("SITEDESIGNPRO", "SDPPARKINGPOVRSINA", CommandFlags.Modal)]
        public void Area() => CommandContext.RunMajor("SDPPARKINGPOVRSINA", "Parking na površini (SDPPARKINGPOVRSINA)", ctx =>
        {
            double k = ctx.K;
            List<SiteElement> existing = ctx.ExistingElements();
            int last = LastNumber(existing);
            var form = new Form("Parking na površini", "parking-povrsina",
                "Odaberete zatvorenu granicu parkinga, a program rasporedi što više mjesta: redovi s prolazima, mjesta za osobe s " +
                "invaliditetom (zakonski procenat, najmanje 1) najbliže ulazu, numeracija redom.");
            form.Choice("kind", "Vrsta mjesta", new[] { ParkingRows.Perpendicular + "|Okomito 2,50 × 5,00", ParkingRows.Angled + "|Pod uglom 45°", ParkingRows.Parallel + "|Paralelno 5,50 × 2,50" }, ParkingRows.Perpendicular);
            form.Number("aisle", "Širina prolaza (m)", 6.0, 3.0, 12.0, "6,00 za dvosmjerni promet uz okomita mjesta; 4,00 jednosmjerno uz mjesta pod 45°; 3,50 uz paralelna.");
            form.Number("percent", "Mjesta za osobe s invaliditetom (%)", 5.0, 0, 100, "Zaokružuje se naviše, najmanje 1 mjesto (samo kod okomitih mjesta).", v => v.Choice("kind") == ParkingRows.Perpendicular, false, true);
            form.Number("margin", "Razmak od granice i prepreka (m)", 0.0, 0, 10, null, null, false, true);
            form.Choice("direction", "Smjer redova", new[] { "Auto|Automatski (najviše mjesta)", "Edge|Uz ivicu koju kliknem" }, "Auto");
            form.Bool("entrance", "Mjesta za invalide što bliže ulazu (kliknem ulaz)", true);
            form.Bool("obstacles", "Ima prepreka unutar granice (ostrva, objekti, drveće) – odabraću ih", false);
            if (last > 0)
            {
                form.Choice("numbering", "Numeracija (u crtežu su mjesta do broja " + last + ")", new[] { "Next|Nastavi od " + (last + 1), "One|Od 1" }, "Next");
                form.Field("numbering").Remember = false;
            }

            FormValues fv = ctx.Ask(form);
            string kind = fv.Choice("kind");
            var options = new ParkingFillOptions
            {
                Kind = kind,
                Aisle = fv.Number("aisle"),
                AccessiblePercent = fv.Number("percent"),
                AccessibleMin = fv.Number("percent") > 0 ? 1 : 0,
                Margin = fv.Number("margin"),
            };
            int first = last > 0 && fv.Choice("numbering") == "Next" ? last + 1 : 1;

            ObjectId cid = ctx.Entity("Odaberite zatvorenu granicu parkinga (polilinija)", typeof(Curve));
            (Ring ring, bool closed) = ElementService.ReadCurve((Entity)ctx.Tr.GetObject(cid, OpenMode.ForRead));
            if (!closed)
            {
                ctx.Write("Granica mora biti zatvorena polilinija.");
                return;
            }

            double z = ring.Vertices[0].Z;
            List<Vec2> boundary = GeometryMath.Tessellate(ring, true, 0.05 * k).Select(v => new Vec2(v.X / k, v.Y / k)).ToList();
            if (fv.Choice("direction") == "Edge")
            {
                Point3d near = ctx.Point("Kliknite blizu ivice uz koju idu redovi")!.Value;
                Vec2 q = new Vec2(near.X / k, near.Y / k);
                int best = 0;
                double bestD = double.MaxValue;
                for (int i = 0; i < boundary.Count; i++)
                {
                    double d = SegmentDistance(q, boundary[i], boundary[(i + 1) % boundary.Count]);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                    }
                }

                options.Direction = (boundary[(best + 1) % boundary.Count] - boundary[best]).Angle;
            }

            if (fv.Bool("entrance"))
            {
                Point3d e = ctx.Point("Ulaz na parking (mjesta za osobe s invaliditetom idu najbliže njemu)")!.Value;
                options.Entrance = new Vec2(e.X / k, e.Y / k);
            }

            var obstacles = new List<IReadOnlyList<Vec2>>();
            if (fv.Bool("obstacles"))
            {
                var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE,CIRCLE,ELLIPSE,SPLINE") });
                PromptSelectionResult r = ctx.Ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\nOdaberite prepreke (zatvorene polilinije, krugove): " }, filter);
                if (r.Status == PromptStatus.OK)
                {
                    foreach (ObjectId id in r.Value.GetObjectIds())
                    {
                        if (id == cid)
                        {
                            continue;
                        }

                        (Ring hr, bool hc) = ElementService.ReadCurve((Entity)ctx.Tr.GetObject(id, OpenMode.ForRead));
                        if (hc)
                        {
                            obstacles.Add(GeometryMath.Tessellate(hr, true, 0.05 * k).Select(v => new Vec2(v.X / k, v.Y / k)).ToList());
                        }
                    }
                }
            }

            ParkingFillResult result = ParkingLotFill.Fill(boundary, obstacles, options, first);
            if (result.Total == 0)
            {
                ctx.Write("U granicu ne stane nijedan red parking mjesta s prolazom (provjerite širinu prolaza i veličinu površine).");
                if (CommandContext.UseDialogs)
                {
                    UI.InfoDialog.Present("Parking na površini", "Nijedno mjesto ne stane", Array.Empty<(string, string)>(),
                        new[] { "Potreban je bar jedan red mjesta uz prolaz: za okomita mjesta i prolaz 6 m to je 11 m širine." }, null);
                }

                return;
            }

            int numbered = result.Total - result.Accessible;
            if (CommandContext.UseDialogs)
            {
                var rows = new List<(string, string)>
                {
                    ("Parking mjesta", result.Total.ToString(CultureInfo.InvariantCulture)),
                    ("Od toga za osobe s invaliditetom", result.Accessible.ToString(CultureInfo.InvariantCulture)),
                    ("Brojevi", numbered > 0 ? first + "–" + (first + numbered - 1) : "—"),
                    ("Redova", result.Rows.Count.ToString(CultureInfo.InvariantCulture)),
                    ("Prolaza", result.Aisles.Count.ToString(CultureInfo.InvariantCulture)),
                    ("Smjer redova", Bs.Num(((result.Direction * 180 / Math.PI) % 180 + 180) % 180, 1) + "°"),
                };
                string choice = UI.InfoDialog.Present("Parking na površini", "Raspored je spreman", rows,
                    new[] { "Prolazi nisu nacrtani kao elementi: provjerite da su povezani s ulazom, pa ih po potrebi nacrtajte kao cestu ili površinu.", "Pojedinačna mjesta se poslije mijenjaju kao i svako drugo (desni klik → Uredi element)." },
                    null, ("draw", "Nacrtaj"), ("cancel", "Odustani"));
                if (choice != "draw")
                {
                    return;
                }
            }

            int arrows = 0;
            foreach (ParkingFillRow row in result.Rows)
            {
                arrows += Draw(ctx, kind, row.Start, row.Along, row.AisleSide, row.Count, row.Accessible, row.FirstNumber, z, existing);
            }

            ctx.Write("Parking na površini: " + result.Total + " mjesta u " + result.Rows.Count + " redova" +
                      (result.Accessible > 0 ? " (" + result.Accessible + " za osobe s invaliditetom)" : string.Empty) +
                      (numbered > 0 ? ", brojevi " + first + "–" + (first + numbered - 1) : string.Empty) +
                      (arrows > 0 ? ", strelica: " + arrows : string.Empty) + ".");
        });

        /// <summary>The outlines of the bays while the aisle side is picked.</summary>
        private static List<PreviewShape> Outline(double k, Vec2 start, Vec2 along, Vec2 side, string kind, int count, int accessible)
        {
            var shapes = new List<PreviewShape>();
            if (along.DistanceTo(start) < 0.01)
            {
                return shapes;
            }

            foreach (ParkingRowBay bay in ParkingRows.Bays(start, along, side, kind, count, accessible, 1))
            {
                Vec2 x = new Vec2(Math.Cos(bay.Rotation), Math.Sin(bay.Rotation)) * bay.RowDir, y = new Vec2(-Math.Sin(bay.Rotation), Math.Cos(bay.Rotation));
                double h = bay.Width / 2, t = kind == ParkingRows.Angled ? bay.Depth : 0;
                Vec2 p0 = bay.Position - (x * h), p1 = bay.Position + (x * h);
                shapes.Add(Shape(k, (short)(bay.Accessible ? 2 : 7), true, p0, p1, p1 + (x * t) + (y * bay.Depth), p0 + (x * t) + (y * bay.Depth)));
            }

            return shapes;
        }

        private static PreviewShape Shape(double k, short color, bool closed, params Vec2[] pts)
        {
            var s = new PreviewShape { Closed = closed, Color = color };
            foreach (Vec2 p in pts)
            {
                s.Points.Add(new Point2d(p.X * k, p.Y * k));
                s.Bulges.Add(0);
            }

            return s;
        }
    }
}
