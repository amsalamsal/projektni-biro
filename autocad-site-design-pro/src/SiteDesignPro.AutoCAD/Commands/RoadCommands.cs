using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SiteDesignPro.AutoCAD.Data;
using SiteDesignPro.AutoCAD.Drawing;
using SiteDesignPro.AutoCAD.Infrastructure;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Roads;
using SiteDesignPro.Core.Text;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace SiteDesignPro.AutoCAD.Commands
{
    /// <summary>
    /// Streets and roads of the drawing as one network: streets (road.street) and the simple roads (access road,
    /// driveway, service route) are elements whose axis is drawn; their carriageway, bike lanes, kerbs, sidewalks, lane
    /// lines and arrows are drawn together, so roads never overlap and every junction gets rounded kerbs. Pedestrian
    /// crossings are elements (road.pedestrian_crossing).
    /// </summary>
    public sealed partial class RoadCommands
    {
        internal const string NetOwner = "roadnet";
        internal const string LayerName = "Saobraćajnice";
        private const string LegacyApp = "SITEDESIGNPRO_CESTA";
        private const string PrefKey = "roadSpec";

        // hatch colours (RGB) and transparency (%)
        private static readonly Dictionary<RoadLevel, (byte R, byte G, byte B, int T)> Fill = new Dictionary<RoadLevel, (byte, byte, byte, int)>
        {
            [RoadLevel.Carriageway] = (196, 196, 196, 30),
            [RoadLevel.Bike] = (128, 0, 32, 30),        // bordo
            [RoadLevel.Kerb] = (150, 150, 150, 0),
            [RoadLevel.Sidewalk] = (70, 70, 70, 30),    // tamno sivi
            [RoadLevel.Edge] = (150, 150, 150, 0),
        };

        /// <summary>True while a road command writes to the drawing (the watcher ignores those changes).</summary>
        internal static bool Busy { get; private set; }

        // ------------------------------------------------------------------ commands

        /// <summary>
        /// Ulica: the cross-section in a window (direction, lanes, lane width, sidewalks, bike lanes, kerb radius, arrows),
        /// then the axis is drawn or picked; the street is an element (road.street) and joins all roads of the drawing.
        /// </summary>
        [CommandMethod("SITEDESIGNPRO", "SDPULICA", CommandFlags.Modal)]
        public void Street() => Guarded(() => CommandContext.RunMajor("SDPULICA", "Ulica (SDPULICA)", ctx =>
        {
            EnsureUnits(ctx);
            RoadSpec spec = RoadSpec.FromParameterString(UI.Preferences.Current.Default(PrefKey, new RoadSpec().ToParameterString()));
            RoadSpec? chosen = CommandContext.UseDialogs ? UI.RoadDialog.Ask(spec, "Ulica", UnitText(ctx)) : AskText(ctx, spec);
            if (chosen == null)
            {
                throw new CommandCancelled();
            }

            foreach (string note in chosen.Normalize())
            {
                ctx.Write(note);
            }

            UI.Preferences.Current.RememberDefault(PrefKey, chosen.ToParameterString());
            ElementType type = ctx.Catalog.RequireType(RoadElements.StreetType);
            ctx.Write("Ulica: " + Describe(chosen) + ".");
            FormValues axis = ctx.Ask(AxisForm(ctx, "Ulica – osovina i visine", "ulica-osovina", "Ulica: " + Describe(chosen) + "."));
            string how = axis.Choice("axis");
            ObjectId axisId;
            var heights = new List<(Point3d Point, double Height)>();
            if (how == "Draw")
            {
                ctx.Write("Nacrtajte osovinu (sredinu kolovoza) u smjeru vožnje desnih traka. Ulica se sama spaja s ulicama i cestama koje dodiruje.");
                List<RoadSpec> present = RoadElements.Specs(ctx.ExistingElements(), ctx.Catalog, ctx.K);
                axisId = DrawAxisWithHeights(ctx, StreetPreview(ctx.K, chosen, present), axis, out heights);
                if (axisId.IsNull)
                {
                    ctx.Write("Osovina nije nacrtana.");
                    return;
                }
            }
            else
            {
                axisId = ctx.Entity("Odaberite osovinu (polilinija, linija ili luk; može i postojeća cesta)", typeof(Curve));
            }

            var entity = (Entity)ctx.Tr.GetObject(axisId, OpenMode.ForRead);
            ManagedElement? existing = ElementStore.IsManaged(entity) ? ctx.Svc.Read(entity) : null;
            if (existing?.Element != null)
            {
                if (!RoadElements.IsNetworkRoad(existing.Type))
                {
                    ctx.Write("Odabrani objekat je element druge vrste (" + existing.Type?.Name + "); odaberite osovinu ili cestu.");
                    return;
                }

                SiteElement asStreet = AsStreet(existing.Element, chosen);
                asStreet.Parameters[RoadElements.VerticalRadiusParameter] = ParamValue.Of(axis.Number("vradius"));
                ctx.Svc.Update(existing, asStreet);
                ctx.Write("Cesta " + existing.Element.Label + " je postala ulica s ovim presjekom.");
            }
            else
            {
                Dictionary<string, ParamValue> streetParams = Params(chosen);
                streetParams[RoadElements.VerticalRadiusParameter] = ParamValue.Of(axis.Number("vradius"));
                if (PlacementCommands.ConvertCurves(ctx, type, new[] { axisId }, streetParams) == 0)
                {
                    return;
                }
            }

            // the height written at every point of the axis: an elevation mark there
            if (heights.Count > 0)
            {
                ElementType mark = ctx.Catalog.RequireType(RoadElements.LevelMarkType);
                foreach ((Point3d at, double height) in heights)
                {
                    SiteElement e = ctx.NewElement(mark, new PointGeometry(new Vec3(at.X, at.Y, 0), 0), ctx.ExistingElements());
                    e.Parameters["level"] = ParamValue.Of(height);
                    ctx.Svc.Create(e);
                }
            }

            Rebuild(ctx, true);
        }));

        /// <summary>
        /// The axis of a street drawn point by point with the height of every point: the height of the first point is
        /// asked (relative to the base elevation of the roads), then whether the other points have the same height or
        /// each its own; with different heights, the height is asked after every point. Enter ends, [Zatvori] closes,
        /// [Ponisti] takes the last point back.
        /// </summary>
        /// <summary>
        /// The questions about the axis of a street or road in one window: drawn or picked, the base elevation of the
        /// roads (only while it is not set), the height of the first point (or that of the road it starts on) and
        /// whether the other points have the same height or each its own.
        /// </summary>
        internal static Form AxisForm(CommandContext ctx, string title, string id, string intro)
        {
            RoadLevelSettings levels = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
            Func<FormValues, bool> draw = v => v.Is("axis", "Draw");
            var f = new Form(title, id, intro + " Nakon „U redu“ crtate osovinu (sredinu kolovoza) u smjeru vožnje desnih traka; Enter završava, Z zatvara, P vraća zadnju tačku.");
            f.Choice("axis", "Osovina", new[] { "Draw|Nacrtaj sada", "Select|Odaberi postojeću liniju" }, "Draw", "Odaberi: polilinija, linija ili luk u crtežu, ili postojeća cesta.");
            if (!levels.Defined)
            {
                f.Number("base", "Osnovna (nulta) visina saobraćajnica (m n.v.)", 0, null, null, "Zadaje se jednom za crtež; mijenja se s Visine saobraćajnica.", null, true, true);
            }

            string baseText = levels.Defined ? Bs.Num(levels.Base, 2) + " m n.v." : "osnovnu";
            f.Bool("fromRoad", "Ako osovina počinje na postojećoj ulici/cesti, prva tačka dobija njenu visinu", true, null, draw);
            f.Number("start", "Visina prve tačke u odnosu na " + baseText + " (m, + ili -)", 0, null, null, "Npr. 0,00, -1,20 ili 2,50.", draw, true, true);
            f.Choice("heights", "Visine ostalih tačaka", new[] { "Same|Iste kao prva", "Different|Upisujem za svaku tačku" }, "Same", "Upisujem: poslije svakog klika otvara se prozor za visinu te tačke.", draw);
            f.Field("start").Remember = false;
            f.Number("vradius", "Vertikalno zaobljenje nivelete: radijus (m; 0 = bez zaobljenja)", 0, 0, 100000,
                     "Gdje se nagib mijenja (između kota), niveleta se zaobljava parabolom ovog radijusa, npr. 500–2000 m. Mijenja se i kasnije u Uredi element.", null, false, true);
            return f;
        }

        private static ObjectId DrawAxisWithHeights(CommandContext ctx, Func<List<Point3d>, List<PreviewShape>> preview, FormValues answers, out List<(Point3d Point, double Height)> heights)
        {
            heights = new List<(Point3d, double)>();
            RoadLevelSettings levels = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
            if (!levels.Defined)
            {
                levels.Flat = false;
                levels.Base = answers.Number("base");
                levels.Write(ctx.Db, ctx.Tr);
            }
            else if (levels.Flat)
            {
                levels.Flat = false;
                levels.Write(ctx.Db, ctx.Tr);
            }

            Point3d? first = ctx.Point("Prva tačka osovine");
            if (first == null)
            {
                return ObjectId.Null;
            }

            // at an existing road the new one starts at its height
            double? there = answers.Bool("fromRoad") ? RoadElements.LevelNear(ctx.ExistingElements(), ctx.Catalog, ctx.K, new Vec2(first.Value.X / ctx.K, first.Value.Y / ctx.K)) : null;
            string prompt = "Visina tačke u odnosu na osnovnu " + Bs.Num(levels.Base, 2) + " m n.v. (+X,XX ili -X,XX)";
            double height = there ?? Relative(ctx, answers.Number("start"), levels.Base);
            if (there.HasValue)
            {
                ctx.Write("Prva tačka je na postojećoj saobraćajnici: visina " + Bs.Num(there.Value, 2) + " m u odnosu na osnovnu.");
            }

            bool same = answers.Choice("heights") != "Different";
            var pts = new List<Point3d> { first.Value };
            var values = new List<double> { height };
            bool closed = false;
            while (true)
            {
                var jig = new PolylineJig(pts, preview);
                PromptResult r = ctx.Ed.Drag(jig);
                if (r.Status == PromptStatus.Keyword && r.StringResult == "Close" && pts.Count >= 3)
                {
                    closed = true;
                    break;
                }

                if (r.Status == PromptStatus.Keyword && r.StringResult == "Undo")
                {
                    if (pts.Count > 1)
                    {
                        pts.RemoveAt(pts.Count - 1);
                        values.RemoveAt(values.Count - 1);
                    }

                    continue;
                }

                if (r.Status == PromptStatus.None)
                {
                    break;
                }

                if (r.Status != PromptStatus.OK)
                {
                    throw new CommandCancelled();
                }

                Point3d p = jig.Current;
                if (pts.Count >= 3 && p.DistanceTo(pts[0]) < 1e-6)
                {
                    closed = true;
                    break;
                }

                if (p.DistanceTo(pts[pts.Count - 1]) > 1e-9)
                {
                    double last = values[values.Count - 1];
                    double value = last;
                    if (!same)
                    {
                        value = Relative(ctx, ctx.Number(prompt, last, true, true), levels.Base);
                        double run = p.DistanceTo(pts[pts.Count - 1]) / ctx.K;
                        if (run > 1e-6 && Math.Abs(value - last) / run > RoadLevels.MaxRoadSlope + 1e-9)
                        {
                            ctx.Write("UPOZORENJE: uzdužni nagib do ove tačke je " + Bs.Num(Math.Abs(value - last) / run * 100, 2) + " % (dozvoljeno najviše 10 %).");
                        }
                    }

                    pts.Add(p);
                    values.Add(value);
                }
            }

            if (pts.Count < 2)
            {
                ctx.Write("Za trasu su potrebne najmanje 2 tačke.");
                return ObjectId.Null;
            }

            for (int i = 0; i < pts.Count; i++)
            {
                heights.Add((pts[i], values[i]));
            }

            return PlacementCommands.AddPolyline(ctx, pts, closed);
        }

        /// <summary>
        /// The live preview while the axis of a street is drawn: the edges of the carriageway, kerbs, bike lanes and
        /// sidewalks with the bends rounded, and the lane lines, as the street will be built.
        /// </summary>
        internal static Func<List<Point3d>, List<PreviewShape>> StreetPreview(double k, RoadSpec spec, IReadOnlyList<RoadSpec>? present = null) => pts =>
        {
            var shapes = new List<PreviewShape>();
            RoadNetworkResult? res = RoadElements.Preview(pts.Select(p => new Vec2(p.X / k, p.Y / k)).ToList(), spec, present);
            if (res == null)
            {
                return shapes;
            }

            foreach (KeyValuePair<RoadLevel, List<RoadLoop>> kv in res.Outlines)
            {
                short color = kv.Key == RoadLevel.Carriageway ? (short)7 : kv.Key == RoadLevel.Bike ? (short)14 : kv.Key == RoadLevel.Sidewalk ? (short)9 : (short)8;
                foreach (RoadLoop loop in kv.Value)
                {
                    var shape = new PreviewShape { Closed = true, Color = color };
                    for (int i = 0; i < loop.Points.Count; i++)
                    {
                        shape.Points.Add(new Point2d(loop.Points[i].X * k, loop.Points[i].Y * k));
                        shape.Bulges.Add(i < loop.Bulges.Count ? loop.Bulges[i] : 0);
                    }

                    shapes.Add(shape);
                }
            }

            foreach (RoadMarking m in res.Markings)
            {
                var shape = new PreviewShape { Color = 7 };
                shape.Points.AddRange(m.Points.Select(q => new Point2d(q.X * k, q.Y * k)));
                shapes.Add(shape);
            }

            return shapes;
        };

        /// <summary>Changes the cross-section of a street (or turns a simple road into a street) in the same window.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPULICAUREDI", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void EditStreet() => Guarded(() => CommandContext.Run("SDPULICAUREDI", ctx =>
        {
            List<ManagedElement> roads = ctx.Svc.ReadAll().Where(m => m.Element != null && RoadElements.IsNetworkRoad(m.Type)).ToList();
            if (roads.Count == 0)
            {
                ctx.Write("U crtežu nema ulica ni cesta. Nova ulica: Ulica (SDPULICA).");
                return;
            }

            // a street already selected (right click → Uredi ulicu) is taken as it is
            Point3d? pick = null;
            PromptSelectionResult implied = ctx.Ed.SelectImplied();
            if (implied.Status == PromptStatus.OK)
            {
                foreach (ObjectId id in implied.Value.GetObjectIds())
                {
                    ManagedElement? m = roads.FirstOrDefault(r => r.ObjectId == id);
                    if (m?.Element?.Geometry is PathGeometry pg && pg.Ring.Count >= 2)
                    {
                        Vec3 a = pg.Ring.Vertices[0], b = pg.Ring.Vertices[1];
                        pick = new Point3d((a.X + b.X) / 2, (a.Y + b.Y) / 2, 0);
                        break;
                    }
                }

                ctx.Ed.SetImpliedSelection(Array.Empty<ObjectId>());
            }

            pick ??= ctx.Point("Kliknite ulicu ili cestu");
            if (!pick.HasValue)
            {
                return;
            }

            (ManagedElement? road, RoadSpec? spec, _, _, double dist) = Nearest(ctx, roads, pick.Value);
            if (road?.Element == null || spec == null || dist > Math.Max(spec.Extent(RoadLevel.Edge, true), spec.Extent(RoadLevel.Edge, false)) + 2)
            {
                ctx.Write("Na tom mjestu nema ulice ni ceste.");
                return;
            }

            bool street = road.Type!.Id == RoadElements.StreetType;
            ctx.Write((street ? "Ulica " : road.Type.Name + " ") + road.Element.Label + ": " + Describe(spec) + ".");
            if (!street)
            {
                ctx.Write("Ova cesta je zadana samo širinom; u prozoru joj možete dati trake, trotoare i staze (postaje ulica).");
            }

            RoadSpec? chosen = CommandContext.UseDialogs ? UI.RoadDialog.Ask(spec, "Uredi ulicu " + road.Element.Label, UnitText(ctx)) : AskText(ctx, spec);
            if (chosen == null)
            {
                throw new CommandCancelled();
            }

            foreach (string note in chosen.Normalize())
            {
                ctx.Write(note);
            }

            ctx.Svc.Update(road, AsStreet(road.Element, chosen));
            UI.Preferences.Current.RememberDefault(PrefKey, chosen.ToParameterString());
            Rebuild(ctx, true);
        }));

        /// <summary>Redraws carriageways, kerbs, sidewalks, lane lines and arrows of all streets and roads.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPCESTEOSVJEZI", CommandFlags.Modal)]
        public void RefreshRoads() => Guarded(() => CommandContext.Run("SDPCESTEOSVJEZI", ctx => Rebuild(ctx, true)));

        /// <summary>Quiet redraw started automatically after a street or road was changed, moved, copied or erased.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPCESTEAUTO", CommandFlags.Modal | CommandFlags.NoHistory)]
        public void AutoRefresh() => Guarded(() => CommandContext.Run("SDPCESTEAUTO", ctx =>
        {
            // on a big drawing the redraw takes time: it is skipped when nothing the roads are drawn from has
            // changed (a label, a layer or a colour of an axis, an axis moved and moved back)
            List<SiteElement> now = ctx.Svc.ReadAll().Where(m => m.Element != null && m.Type != null).Select(m => m.Element!).ToList();
            if (LastDrawn.TryGetValue(ctx.Db, out string? before) && before == Signature(now) && ctx.Svc.Aux(NetOwner).Any())
            {
                return;
            }

            Rebuild(ctx, false);
        }));

        /// <summary>What the roads of each drawing were last drawn from (<see cref="Signature"/>).</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Database, string> LastDrawn = new System.Runtime.CompilerServices.ConditionalWeakTable<Database, string>();

        /// <summary>The elements the road network is drawn from (streets and roads, crossings, marks, garage ramps).</summary>
        internal static bool DrawsRoads(string? type) => type != null && (type == RoadElements.CrossingType || type == RoadElements.HatchedAreaType || type == RoadElements.LevelMarkType ||
            type == RoadElements.RampMarkType || type == RoadElements.RampSectionType || type == GarageRamp.Type || RoadElements.IsNetworkRoad(AcadEnv.Catalog.FindType(type)));

        /// <summary>A fingerprint of everything the road network is drawn from: ids, types, parameters and geometry.</summary>
        internal static string Signature(IEnumerable<SiteElement> elements)
        {
            var sb = new System.Text.StringBuilder();
            foreach (SiteElement e in elements.Where(x => DrawsRoads(x.TypeId)).OrderBy(x => x.Id, StringComparer.Ordinal))
            {
                sb.Append(e.Id).Append('|').Append(e.TypeId).Append('|').Append(e.Parameters.ToJson().ToJsonString()).Append('|');
                e.Geometry.Transform(v =>
                {
                    sb.Append(v.X.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(v.Y.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(v.Z.ToString("R", CultureInfo.InvariantCulture)).Append(';');
                    return v;
                });
                if (e.Geometry is PointGeometry pg)
                {
                    sb.Append('r').Append(pg.Rotation.ToString("R", CultureInfo.InvariantCulture));
                }
                else if (e.Geometry is PathGeometry path)
                {
                    sb.Append(path.Closed ? 'c' : 'o');
                }

                sb.Append('\n');
            }

            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString())));
        }

        /// <summary>
        /// Pedestrian crossing as an element (road.pedestrian_crossing): white 0,50 m bars with 0,50 m gaps across all
        /// lanes; on a street or road it turns itself and takes the number and width of the lanes.
        /// </summary>
        [CommandMethod("SITEDESIGNPRO", "SDPPJESACKIPRIJELAZ", CommandFlags.Modal)]
        public void Crossing() => Guarded(() => CommandContext.Run("SDPPJESACKIPRIJELAZ", ctx =>
        {
            double k = ctx.K;
            Point3d? at = ctx.Point("Mjesto pješačkog prijelaza (klik na ulicu ili cestu)");
            if (!at.HasValue)
            {
                return;
            }

            List<ManagedElement> roads = ctx.Svc.ReadAll().Where(m => m.Element != null && RoadElements.IsNetworkRoad(m.Type)).ToList();
            int lanes = 2;
            double lw = 3.0;
            Vec2 centre = new Vec2(at.Value.X / k, at.Value.Y / k);
            Vec2 dir;
            bool onRoad = false;
            (ManagedElement? road, RoadSpec? spec, Vec2 foot, Vec2 roadDir, double dist) = roads.Count > 0 ? Nearest(ctx, roads, at.Value) : (null, null, centre, new Vec2(1, 0), double.MaxValue);
            if (spec != null && dist <= Math.Max(spec.CarriagewayLeft, spec.CarriagewayRight) + 1.0)
            {
                onRoad = true;
                lanes = spec.TotalLanes;
                lw = spec.LaneWidth;
                dir = roadDir;
                centre = foot + (dir.Perp() * ((spec.CarriagewayLeft - spec.CarriagewayRight) / 2));
                ctx.Write((road?.Element?.Label ?? string.Empty) + ": " + Bs.Count(lanes, "traka", "trake", "traka") + " × " + Bs.Num(lw, 2) + " m; prijelaz ide okomito na osovinu, preko cijelog kolovoza.");
            }
            else
            {
                double a = ctx.Angle("Smjer ulice (drugi klik ili ugao)", at.Value, 0);
                dir = new Vec2(Math.Cos(a), Math.Sin(a));
            }

            var form = new Form("Pješački prijelaz", "pjesacki-prijelaz", onRoad
                ? "Prijelaz ide okomito na osovinu, preko cijelog kolovoza; broj i širina traka su preuzeti s ulice."
                : "Prijelaz preko kolovoza zadanog broja traka.");
            form.Integer("lanes", "Broj traka", lanes, 1, 6);
            form.Number("laneWidth", "Širina saobraćajne trake (m)", lw, 1, 5);
            form.Number("length", "Širina prijelaza – dužina pruga (m)", 4.0, 1, 10, "Najmanje 3,00 m, uobičajeno 4,00 m.");
            form.Choice("kind", "Vrsta prijelaza", new[] { "Plain|Samo pješački", "Bike|S biciklističkom stazom 80 cm" }, "Plain");
            form.Field("lanes").Remember = false;
            form.Field("laneWidth").Remember = false;
            FormValues fv = ctx.Ask(form);
            lanes = fv.Integer("lanes");
            lw = fv.Number("laneWidth");
            double length = fv.Number("length");
            bool bikeStrip = fv.Choice("kind") == "Bike";
            if (lw < 1 || length < 1)
            {
                ctx.Write("Širina trake i prijelaza moraju biti najmanje 1 m.");
                return;
            }

            // the bars (0,50 m, gaps 0,50 m) cover the carriageway and are centred on it; the outline runs exactly
            // around them, its first edge along the road, so the stripes lie along the road as in SketchUp
            int bars = Math.Max(1, (int)Math.Floor(((lanes * lw) + 0.5) / 1.0 + 1e-9));
            double across = (bars * 0.5) + ((bars - 1) * 0.5);
            Vec2 side = dir.Perp();
            Vec2 c0 = centre - (dir * (length / 2)) - (side * (across / 2));
            var ring = new Ring(new List<Vec3>
            {
                (c0 * k).WithZ(0), ((c0 + (dir * length)) * k).WithZ(0), ((c0 + (dir * length) + (side * across)) * k).WithZ(0), ((c0 + (side * across)) * k).WithZ(0),
            });
            ElementType type = ctx.Catalog.RequireType(RoadElements.CrossingType);
            SiteElement crossing = ctx.NewElement(type, new PolygonGeometry(ring), ctx.ExistingElements());
            crossing.Parameters["stripeWidth"] = ParamValue.Of(0.5);
            crossing.Parameters["gapWidth"] = ParamValue.Of(0.5);
            crossing.Parameters["bikeLane"] = ParamValue.Of(bikeStrip);
            ctx.Svc.Create(crossing);
            if (roads.Count > 0)
            {
                Rebuild(ctx, false); // lane lines and arrows stop at the crossing
            }

            ctx.Write("Pješački prijelaz " + crossing.Label + ": " + bars + " pruga 0,50 m s razmakom 0,50 m preko " + Bs.Num(lanes * lw, 2) + " m kolovoza, dužina pruga " + Bs.Num(length, 2) + " m" +
                      (onRoad ? string.Empty : " (slobodno postavljen)") +
                      (bikeStrip ? "; biciklistička staza 0,80 m lijevo od prijelaza (plava, RAL 5010), rampe za invalide šire za 0,80 m (2,00 m)" : string.Empty) + ". Pomjera se i uređuje kao svaki element; linije traka se na njemu prekidaju.");
        }));

        // ------------------------------------------------------------------ network

        /// <summary>Redraws the road network from another command (the watcher stays on afterwards).</summary>
        internal static void RebuildNow(CommandContext ctx)
        {
            bool was = Busy;
            try
            {
                Rebuild(ctx, false);
            }
            finally
            {
                Busy = was;
            }
        }

        /// <summary>A height typed as m n.v. (e.g. 501,00 with the base at 500,00) becomes the height relative to the base.</summary>
        internal static double Relative(CommandContext ctx, double value, double baseLevel)
        {
            double r = RoadLevels.ToRelative(value, baseLevel);
            if (r != value)
            {
                ctx.Write("Upisano je " + Bs.Num(value, 2) + " m n.v. (apsolutna visina); uzeto je " + LevelText(r) + " u odnosu na osnovnu " + Bs.Num(baseLevel, 2) + " m n.v.");
            }

            return r;
        }

        /// <summary>
        /// Road elevation marks and garage ramps whose heights were typed as absolute elevations (m n.v.) instead of
        /// heights relative to the base elevation: the heights are converted in the drawing. Returns how many changed.
        /// </summary>
        internal static int FixAbsoluteLevels(CommandContext ctx)
        {
            RoadLevelSettings levels = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
            if (!levels.Defined || Math.Abs(levels.Base) < RoadLevels.AbsoluteThreshold)
            {
                return 0;
            }

            int n = 0;
            foreach (ManagedElement m in ctx.Svc.ReadAll().Where(x => x.Element != null && !x.IsCopy))
            {
                SiteElement e = m.Element!;
                string[] keys = e.TypeId == RoadElements.LevelMarkType ? new[] { "level" }
                    : e.TypeId == GarageRamp.Type ? new[] { "startLevel", "endLevel", "ceilingLevel" }
                    : Array.Empty<string>();
                bool changed = false;
                foreach (string key in keys)
                {
                    double v = e.Parameters.Number(key, 0);
                    double r = RoadLevels.ToRelative(v, levels.Base);
                    if (r != v)
                    {
                        e.Parameters[key] = ParamValue.Of(r);
                        changed = true;
                    }
                }

                if (changed)
                {
                    ctx.Svc.Update(m, e);
                    n++;
                }
            }

            if (n > 0)
            {
                ctx.Write("Visine " + n + " elemenata (kote saobraćajnica, garažne rampe) bile su upisane kao apsolutne (m n.v.); pretvorene su u visine u odnosu na osnovnu " + Bs.Num(levels.Base, 2) + " m n.v.");
            }

            return n;
        }

        internal static RoadNetworkResult? Rebuild(CommandContext ctx, bool verbose)
        {
            Busy = true;
            MigrateLegacy(ctx);
            FixAbsoluteLevels(ctx);
            List<ManagedElement> managed = ctx.Svc.ReadAll().Where(m => m.Element != null && m.Type != null).ToList();
            List<ManagedElement> roads = managed.Where(m => RoadElements.IsNetworkRoad(m.Type)).ToList();
            if (RoundAxes(ctx, roads) > 0)
            {
                managed = ctx.Svc.ReadAll().Where(m => m.Element != null && m.Type != null).ToList();
                roads = managed.Where(m => RoadElements.IsNetworkRoad(m.Type)).ToList();
            }
            foreach (ManagedElement m in roads)
            {
                // drawings made before the road network: the road was a wide band with its own edges
                ctx.Svc.EraseAux(m.Element!.Id, "edge");
                if (ctx.Tr.GetObject(m.ObjectId, OpenMode.ForRead) is Polyline pl && Math.Abs(pl.ConstantWidth) > 1e-9)
                {
                    pl.UpgradeOpen();
                    pl.ConstantWidth = 0;
                }
            }

            // a locked road layer is unlocked for the redraw and locked again afterwards
            ObjectId layerId = RoadLayer(ctx);
            var layerRecord = (LayerTableRecord)ctx.Tr.GetObject(layerId, OpenMode.ForWrite);
            bool wasLocked = layerRecord.IsLocked;
            layerRecord.IsLocked = false;
            try
            {
                List<SiteElement> elements = managed.Select(m => m.Element!).ToList();
                RoadNetworkResult? res = Redraw(ctx, elements, roads.Count, verbose);
                DrawLevels(ctx, elements);
                DrawGarageRamps(ctx, elements);
                LastDrawn.Remove(ctx.Db);
                LastDrawn.Add(ctx.Db, Signature(elements));
                return res;
            }
            finally
            {
                layerRecord.IsLocked = wasLocked;
            }
        }

        /// <summary>
        /// Rounds the sharp bends of the road axes (between two straight segments) with the radius of the road, so the
        /// drawn axis follows the curved road. Returns the number of axes changed.
        /// </summary>
        private static int RoundAxes(CommandContext ctx, List<ManagedElement> roads)
        {
            int changed = 0;
            foreach (ManagedElement m in roads)
            {
                if (m.IsCopy || !(ctx.Tr.GetObject(m.ObjectId, OpenMode.ForRead) is Polyline pl) || pl.NumberOfVertices < 3)
                {
                    continue;
                }

                RoadSpec? spec = RoadElements.Spec(m.Element!, m.Type!, ctx.K);
                if (spec == null)
                {
                    continue;
                }

                var pts = new List<Vec2>();
                var bulges = new List<double>();
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    Point2d p = pl.GetPoint2dAt(i);
                    pts.Add(new Vec2(p.X, p.Y));
                    bulges.Add(pl.GetBulgeAt(i));
                }

                if (Math.Abs(pl.Elevation) > 1e-9)
                {
                    // all road lines lie at Z = 0,00; heights come from the elevation marks
                    if (!pl.IsWriteEnabled)
                    {
                        pl.UpgradeOpen();
                    }

                    pl.Elevation = 0;
                    changed++;
                }

                (List<Vec2> Points, List<double> Bulges)? rounded = RoadElements.RoundedAxis(pts, bulges, pl.Closed, spec, ctx.K);
                if (rounded == null)
                {
                    continue;
                }

                if (!pl.IsWriteEnabled)
                {
                    pl.UpgradeOpen();
                }

                int old = pl.NumberOfVertices;
                List<Vec2> np = rounded.Value.Points;
                for (int i = 0; i < np.Count; i++)
                {
                    pl.AddVertexAt(old + i, new Point2d(np[i].X, np[i].Y), rounded.Value.Bulges[i], 0, 0);
                }

                for (int i = old - 1; i >= 0; i--)
                {
                    pl.RemoveVertexAt(i);
                }

                changed++;
            }

            return changed;
        }

        private static RoadNetworkResult? Redraw(CommandContext ctx, List<SiteElement> elements, int roadCount, bool verbose)
        {
            EraseNetwork(ctx);
            RoadNetworkResult? res = roadCount == 0 ? null : RoadElements.Network(elements, ctx.Catalog, ctx.K);
            if (res == null)
            {
                if (verbose)
                {
                    ctx.Write("U crtežu nema ulica ni cesta.");
                }

                return null;
            }

            double k = ctx.K;
            ObjectId layer = RoadLayer(ctx);
            BlockTableRecord ms = ctx.Svc.ModelSpace(OpenMode.ForWrite);
            var hatches = new ObjectIdCollection();
            int failed = 0;
            void Add(Entity e, string role, Color? color, int transparency)
            {
                e.SetDatabaseDefaults(ctx.Db);
                e.LayerId = layer;
                if (color != null)
                {
                    e.Color = color;
                }

                if (transparency > 0)
                {
                    e.Transparency = new Transparency((byte)Math.Round(255 * (100 - transparency) / 100.0));
                }

                ms.AppendEntity(e);
                ctx.Tr.AddNewlyCreatedDBObject(e, true);
                ElementStore.WriteAux(e, NetOwner, role, ctx.Tr);
            }

            string bikeText = (res.EffectiveRadius - res.ActualRadius).ToString("0.###", CultureInfo.InvariantCulture) + ":" + res.ActualRadius.ToString("0.###", CultureInfo.InvariantCulture);
            foreach (KeyValuePair<RoadLevel, List<RoadRegion>> band in res.Bands)
            {
                (byte r, byte g, byte b, int t) = Fill[band.Key];
                foreach (RoadRegion region in band.Value)
                {
                    try
                    {
                        Hatch h = RegionHatch(region, k);
                        Add(h, "povrsina:" + (int)band.Key + ":" + bikeText, Color.FromRgb(r, g, b), t);
                        hatches.Add(h.ObjectId);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception ex)
                    {
                        failed++;
                        Log.Info("Šrafura saobraćajnice nije nacrtana: " + ex.Message);
                    }
                }
            }

            double bike = res.EffectiveRadius - res.ActualRadius;
            foreach (KeyValuePair<RoadLevel, List<RoadLoop>> level in res.Outlines)
            {
                foreach (RoadLoop loop in level.Value)
                {
                    Add(LoopPolyline(loop, k), "rub:" + (int)level.Key + ":" + bike.ToString("0.###", CultureInfo.InvariantCulture), null, 0);
                }
            }

            Color white = Color.FromRgb(255, 255, 255);
            foreach (RoadMarking m in res.Markings)
            {
                var pl = new Polyline();
                for (int i = 0; i < m.Points.Count; i++)
                {
                    pl.AddVertexAt(i, new Point2d(m.Points[i].X * k, m.Points[i].Y * k), 0, 0, 0);
                }

                pl.ConstantWidth = 0.12 * k;
                Add(pl, m.Parking ? "oznaka:parking" : m.Centre ? "oznaka:sredina" : "oznaka:traka", white, 0);
            }

            foreach (RoadArrow a in res.Arrows)
            {
                try
                {
                    var outline = new RoadLoop(a.Outline(), a.Outline().Select(_ => 0.0).ToList());
                    Hatch h = RegionHatch(new RoadRegion(outline, new List<RoadLoop>(), 0), k);
                    Add(h, "strelica", white, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            foreach (RoadLoop ramp in res.Ramps)
            {
                try
                {
                    Hatch h = RegionHatch(new RoadRegion(ramp, new List<RoadLoop>(), 0), k);
                    Add(h, "rampa", Color.FromRgb(42, 42, 42), 15); // darker grey than the sidewalk
                    Add(LoopPolyline(ramp, k), "rampa:rub", null, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            // the bike lane lowered across a driveway: dark bordo like an accessible ramp, its kerb in kerb grey
            foreach (RoadRegion region in res.BikeRamps)
            {
                try
                {
                    Hatch h = RegionHatch(region, k);
                    Add(h, "staza:spustena", Color.FromRgb(74, 12, 24), 15);
                    hatches.Add(h.ObjectId);
                    Add(LoopPolyline(region.Outer, k), "staza:spustena:rub", null, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            foreach (RoadRegion region in res.KerbRamps)
            {
                try
                {
                    (byte r, byte g, byte b, int t) = Fill[RoadLevel.Kerb];
                    Hatch h = RegionHatch(region, k);
                    Add(h, "ivicnjak:spusteni", Color.FromRgb(r, g, b), t);
                    hatches.Add(h.ObjectId);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            // the sidewalk lowered beside a driveway (an accessible ramp down to the carriageway): darker than the
            // sidewalk, like the kerb ramps; its kerb in kerb grey
            foreach (RoadRegion region in res.WalkRamps)
            {
                try
                {
                    Hatch h = RegionHatch(region, k);
                    Add(h, "rampa:trotoar", Color.FromRgb(42, 42, 42), 15);
                    hatches.Add(h.ObjectId);
                    Add(LoopPolyline(region.Outer, k), "rampa:rub", null, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            foreach (RoadRegion region in res.WalkKerbRamps)
            {
                try
                {
                    (byte r, byte g, byte b, int t) = Fill[RoadLevel.Kerb];
                    Hatch h = RegionHatch(region, k);
                    Add(h, "ivicnjak:spusteni", Color.FromRgb(r, g, b), t);
                    hatches.Add(h.ObjectId);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            // the kerb behind parking bays (lowered): kerb grey
            foreach (RoadRegion region in res.ParkingKerbs)
            {
                try
                {
                    (byte r, byte g, byte b, int t) = Fill[RoadLevel.Kerb];
                    Hatch h = RegionHatch(region, k);
                    Add(h, "ivicnjak:parking", Color.FromRgb(r, g, b), t);
                    hatches.Add(h.ObjectId);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            // trees and street lights along the sidewalks: the plan symbols of their element types
            foreach (RoadFurniture f in res.Furniture)
            {
                try
                {
                    ElementType? ft = ctx.Catalog.FindType(f.TypeId);
                    if (ft == null)
                    {
                        continue;
                    }

                    ObjectId block = ctx.Svc.SymbolBlockFor(ft, ft.CreateDefaultParameters());
                    Add(new BlockReference(new Point3d(f.Position.X * k, f.Position.Y * k, 0), block) { Rotation = f.Angle }, f.TypeId == RoadNetwork.TreeType ? "drvo" : "rasvjeta", null, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            // cycle strips beside the pedestrian crossings: RAL 5010, 30 % transparent
            foreach (List<Vec2> strip in RoadElements.BikeStrips(elements, k))
            {
                try
                {
                    var loop = new RoadLoop(strip, strip.Select(_ => 0.0).ToList());
                    Hatch h = RegionHatch(new RoadRegion(loop, new List<RoadLoop>(), 0), k);
                    Add(h, "prijelaz:bicikl", Color.FromRgb(0, 79, 124), 30);
                    Add(LoopPolyline(loop, k), "prijelaz:bicikl:rub", Color.FromRgb(0, 79, 124), 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            if (hatches.Count > 0)
            {
                var dot = (DrawOrderTable)ctx.Tr.GetObject(ms.DrawOrderTableId, OpenMode.ForWrite);
                dot.MoveToBottom(hatches);
            }

            if (verbose)
            {
                foreach (string note in res.Notes)
                {
                    ctx.Write("  " + note);
                }

                int junctions = res.Outlines.TryGetValue(RoadLevel.Carriageway, out List<RoadLoop>? edges)
                    ? edges.Sum(l => l.ArcRadii().Count(r => Math.Abs(r - res.EffectiveRadius) < 0.05))
                    : 0;
                ctx.Write(Bs.T("Ulice i ceste ({0}): kolovoz {1}, biciklističke staze {2}, trotoari {3}; {4} oznaka traka, {5} strelica; zaobljenih uglova raskrsnica: {6}; rampi za invalide: {7}.",
                    roadCount, Bs.SquareMeters(res.Area(RoadLevel.Carriageway), 1), Bs.SquareMeters(res.Area(RoadLevel.Bike), 1),
                    Bs.SquareMeters(res.Area(RoadLevel.Sidewalk), 1), res.Markings.Count, res.Arrows.Count, junctions, res.Ramps.Count));
                ctx.Write("Radijus ivičnjaka (stvarni) " + Bs.Meters(res.ActualRadius) + " = efektivni radijus (ivičnjak je na ivici kolovoza)" +
                          ". Radijus luka vidite kad kursor stoji na ivičnjaku. Nakon izmjene, pomjeranja ili brisanja ulice crtež se osvježava sam.");
            }

            if (failed > 0)
            {
                ctx.Write("Upozorenje: " + failed + " površina nije bilo moguće išrafirati (vjerovatno vrlo uske ili samopresijecajuće); provjerite osovine.");
            }

            return res;
        }

        /// <summary>
        /// Elevation marks: the symbol (quartered circle, line, relative height above, absolute height below) and the
        /// longitudinal slope between consecutive marks of a road; slopes over 10 % are reported at once.
        /// </summary>
        internal static void DrawLevels(CommandContext ctx, List<SiteElement> elements)
        {
            double k = ctx.K;
            int failed = 0;
            ObjectId layer = RoadLayer(ctx);
            var ms = (BlockTableRecord)ctx.Tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(ctx.Db), OpenMode.ForWrite);
            void Add(Entity e, string role, Color? color, int transparency)
            {
                e.SetDatabaseDefaults(ctx.Db);
                e.LayerId = layer;
                if (color != null)
                {
                    e.Color = color;
                }

                ms.AppendEntity(e);
                ctx.Tr.AddNewlyCreatedDBObject(e, true);
                ElementStore.WriteAux(e, NetOwner, role, ctx.Tr);
            }

            // elevation marks: the symbol (quartered circle, line, relative height above, absolute height below) and
            // the longitudinal slope between consecutive marks; slopes over 10 % are reported at once
            List<RoadLevelMark> marks = RoadElements.LevelMarks(elements, k);
            if (marks.Count > 0)
            {
                RoadLevelSettings levels = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
                double th = 0.35 * k;
                foreach (RoadLevelMark m in marks)
                {
                    failed += LevelSymbol(ctx, Add, m.Position, m.Value, levels);
                }

                List<RoadProfile> profiles = RoadElements.Profiles(elements, ctx.Catalog, k);
                foreach (RoadProfile prof in profiles)
                {
                    for (int i = 1; i < prof.Points.Count; i++)
                    {
                        (double s0, double h0) = prof.Points[i - 1];
                        (double s1, double h1) = prof.Points[i];
                        if (s1 - s0 < 0.01)
                        {
                            continue;
                        }

                        double slope = Math.Abs(h1 - h0) / (s1 - s0);
                        (Vec2 at, Vec2 dir) = RoadLevels.PointAt(prof.Road.Axis, prof.Road.Closed, (s0 + s1) / 2);
                        double ang = Math.Atan2(dir.Y, dir.X);
                        if (ang > Math.PI / 2 || ang < -Math.PI / 2)
                        {
                            ang += Math.PI;
                        }

                        Vec2 off = at + (dir.Perp() * 0.6);
                        var t = new DBText { Position = new Point3d(off.X * k, off.Y * k, 0), Height = th * 0.8, Rotation = ang, TextString = "i = " + Bs.Num(slope * 100, 2) + " %" + (slope > RoadLevels.MaxRoadSlope + 1e-9 ? " > 10 %!" : string.Empty) };
                        Add(t, slope > RoadLevels.MaxRoadSlope + 1e-9 ? "nagib:previse" : "nagib", slope > RoadLevels.MaxRoadSlope + 1e-9 ? Color.FromRgb(230, 40, 40) : null, 0);
                    }
                }

                // vertical curves: radius and length at the break, below the slope texts
                foreach (RoadProfile prof in profiles)
                {
                    foreach (VerticalCurve c in prof.Curves)
                    {
                        if (prof.After.HasValue && c.Station >= prof.Length - RoadLevels.SameStation)
                        {
                            continue; // the curve where the road goes on as another one is written on that road
                        }

                        (Vec2 at, Vec2 dir) = RoadLevels.PointAt(prof.Road.Axis, prof.Road.Closed, c.Station);
                        double ang = Math.Atan2(dir.Y, dir.X);
                        if (ang > Math.PI / 2 || ang < -Math.PI / 2)
                        {
                            ang += Math.PI;
                        }

                        Vec2 off = at - (dir.Perp() * 1.2);
                        var t = new DBText
                        {
                            Position = new Point3d(off.X * k, off.Y * k, 0), Height = th * 0.7, Rotation = ang,
                            TextString = (c.Crest ? "konveksno" : "konkavno") + " R = " + Bs.Num(c.Radius, 0) + " m, T = " + Bs.Num(c.Tangent, 2) + " m",
                        };
                        Add(t, "zaobljenje", null, 0);
                        if (c.Shortened)
                        {
                            ctx.Write("NAPOMENA: zaobljenje nivelete saobraćajnice " + prof.Road.DisplayName + " na stacionaži " + Bs.Num(c.Station, 2) + " m je R = " +
                                      Bs.Num(c.Radius, 0) + " m umjesto " + Bs.Num(c.Asked, 0) + " m (kote su preblizu; zaobljenje zauzima najviše pola dionice).");
                        }
                    }
                }

                foreach (RoadSlope sl in RoadLevels.Slopes(profiles).Where(x => x.TooSteep))
                {
                    ctx.Write("UPOZORENJE: uzdužni nagib saobraćajnice " + sl.RoadName + " između stacionaža " + Bs.Num(sl.From, 2) + " i " + Bs.Num(sl.To, 2) + " m je " +
                              Bs.Num(sl.Slope * 100, 2) + " % (dozvoljeno najviše 10 %; garažne rampe 17 %).");
                }
            }
        }

        /// <summary>The elevation symbol: quartered circle, line, relative height above and absolute height below.</summary>
        internal static int LevelSymbol(CommandContext ctx, Action<Entity, string, Color?, int> add, Vec2 position, double value, RoadLevelSettings levels)
        {
            double k = ctx.K;
            double th = 0.35 * k;
            int failed = 0;
            Point3d p0 = new Point3d(position.X * k, position.Y * k, 0);
            double r = 0.25 * k;
            add(new Circle(p0, Vector3d.ZAxis, r), "kota", null, 0);
            foreach (int q in new[] { 0, 2 })
            {
                var wedge = new Polyline();
                double a0 = (q * Math.PI / 2) + (Math.PI / 2);
                wedge.AddVertexAt(0, new Point2d(p0.X, p0.Y), 0, 0, 0);
                wedge.AddVertexAt(1, new Point2d(p0.X + (r * Math.Cos(a0)), p0.Y + (r * Math.Sin(a0))), Math.Tan(Math.PI / 8), 0, 0);
                wedge.AddVertexAt(2, new Point2d(p0.X + (r * Math.Cos(a0 + (Math.PI / 2))), p0.Y + (r * Math.Sin(a0 + (Math.PI / 2)))), 0, 0, 0);
                wedge.Closed = true;
                try
                {
                    var hw = new Hatch();
                    hw.SetDatabaseDefaults(ctx.Db);
                    hw.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                    BlockTableRecord msp = (BlockTableRecord)ctx.Tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(ctx.Db), OpenMode.ForWrite);
                    ObjectId wid = msp.AppendEntity(wedge);
                    ctx.Tr.AddNewlyCreatedDBObject(wedge, true);
                    hw.AppendLoop(HatchLoopTypes.Outermost, new ObjectIdCollection(new[] { wid }));
                    hw.EvaluateHatch(true);
                    wedge.Erase();
                    add(hw, "kota", null, 0);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    failed++;
                }
            }

            var line = new Line(new Point3d(p0.X - (0.6 * k), p0.Y, 0), new Point3d(p0.X + (3.2 * k), p0.Y, 0));
            add(line, "kota", null, 0);
            add(new DBText { Position = new Point3d(p0.X + (0.5 * k), p0.Y + (0.1 * k), 0), Height = th, TextString = LevelText(value) }, "kota", null, 0);
            if (levels.Defined)
            {
                add(new DBText { Position = new Point3d(p0.X + (0.5 * k), p0.Y - (0.1 * k) - (th * 0.8), 0), Height = th * 0.7, TextString = Bs.Num(levels.Base + value, 2) + " m n.v." }, "kota", null, 0);
            }

            return failed;
        }

        private static int EraseNetwork(CommandContext ctx)
        {
            int n = 0;
            foreach ((ObjectId id, string _) in ctx.Svc.Aux(NetOwner).ToList())
            {
                if (!id.IsErased)
                {
                    ctx.Tr.GetObject(id, OpenMode.ForWrite).Erase();
                    n++;
                }
            }

            return n;
        }

        /// <summary>The road whose axis is closest to a point, with its cross-section, foot point and direction there (metres).</summary>
        private static (ManagedElement? Road, RoadSpec? Spec, Vec2 Foot, Vec2 Dir, double Dist) Nearest(CommandContext ctx, List<ManagedElement> roads, Point3d p)
        {
            double k = ctx.K;
            Vec2 q = new Vec2(p.X / k, p.Y / k);
            (ManagedElement?, RoadSpec?, Vec2, Vec2, double) best = (null, null, q, new Vec2(1, 0), double.MaxValue);
            foreach (ManagedElement m in roads)
            {
                RoadSpec? s = RoadElements.Spec(m.Element!, m.Type!, k);
                if (s == null)
                {
                    continue;
                }

                int segs = s.Closed ? s.Axis.Count : s.Axis.Count - 1;
                for (int i = 0; i < segs; i++)
                {
                    Vec2 a = s.Axis[i], b = s.Axis[(i + 1) % s.Axis.Count];
                    Vec2 ab = b - a;
                    double len2 = ab.Dot(ab);
                    if (len2 < 1e-12)
                    {
                        continue;
                    }

                    double t = Math.Max(0, Math.Min(1, (q - a).Dot(ab) / len2));
                    Vec2 foot = a + (ab * t);
                    double d = foot.DistanceTo(q);
                    if (d < best.Item5)
                    {
                        best = (m, s, foot, ab.Normalized(), d);
                    }
                }
            }

            return best;
        }

        /// <summary>The cross-section as parameters of a street element.</summary>
        internal static Dictionary<string, ParamValue> Params(RoadSpec s) => new Dictionary<string, ParamValue>(StringComparer.Ordinal)
        {
            ["direction"] = ParamValue.Of(s.OneWay ? "one_way" : "two_way"),
            ["lanesLeft"] = ParamValue.Of((double)s.LanesLeft),
            ["lanesRight"] = ParamValue.Of((double)s.LanesRight),
            ["laneWidth"] = ParamValue.Of(s.LaneWidth),
            ["sidewalkLeft"] = ParamValue.Of(s.SidewalkLeft),
            ["sidewalkRight"] = ParamValue.Of(s.SidewalkRight),
            ["bikeLeft"] = ParamValue.Of(s.BikeLeft),
            ["bikeRight"] = ParamValue.Of(s.BikeRight),
            ["cornerRadius"] = ParamValue.Of(s.CornerRadius),
            ["arrows"] = ParamValue.Of(s.Arrows),
            ["arrowSpacing"] = ParamValue.Of(s.ArrowSpacing),
            ["median"] = ParamValue.Of(s.Median),
            ["parkingLeft"] = ParamValue.Of(RoadElements.ParkingName(s.ParkingLeft)),
            ["parkingRight"] = ParamValue.Of(RoadElements.ParkingName(s.ParkingRight)),
            ["treesLeft"] = ParamValue.Of(s.TreesLeft),
            ["treesRight"] = ParamValue.Of(s.TreesRight),
            ["treeSpacing"] = ParamValue.Of(s.TreeSpacing),
            ["lightsLeft"] = ParamValue.Of(s.LightsLeft),
            ["lightsRight"] = ParamValue.Of(s.LightsRight),
            ["lightSpacing"] = ParamValue.Of(s.LightSpacing),
        };

        /// <summary>The element as a street with the given cross-section (a simple road becomes a street; label and data stay).</summary>
        private static SiteElement AsStreet(SiteElement e, RoadSpec s)
        {
            ElementType street = AcadEnv.Catalog.RequireType(RoadElements.StreetType);
            ParameterSet parameters = e.TypeId == RoadElements.StreetType ? e.Parameters.Clone() : street.CreateDefaultParameters();
            if (e.TypeId != RoadElements.StreetType && e.Parameters.Contains("material"))
            {
                parameters["material"] = e.Parameters["material"];
            }

            foreach (KeyValuePair<string, ParamValue> kv in Params(s))
            {
                parameters[kv.Key] = kv.Value;
            }

            return new SiteElement(e.Id, RoadElements.StreetType, e.Geometry)
            {
                Name = e.TypeId == RoadElements.StreetType ? e.Name : string.Empty,
                Label = e.Label,
                Parameters = parameters,
                Properties = new SortedDictionary<string, string>(e.Properties, StringComparer.Ordinal),
                Custom = e.Custom.Clone(),
                Revision = e.Revision,
                SourceHandle = e.SourceHandle,
                AssetId = e.AssetId,
            };
        }

        /// <summary>Axes of the first road version (cross-section stored on a plain polyline) become street elements.</summary>
        private static void MigrateLegacy(CommandContext ctx)
        {
            RXClass curveClass = RXObject.GetClass(typeof(Curve));
            var legacy = new List<(ObjectId Id, RoadSpec Spec)>();
            foreach (ObjectId id in ctx.Svc.ModelSpace(OpenMode.ForRead))
            {
                if (id.IsErased || !id.ObjectClass.IsDerivedFrom(curveClass))
                {
                    continue;
                }

                var c = (Curve)ctx.Tr.GetObject(id, OpenMode.ForRead);
                using ResultBuffer? rb = c.GetXDataForApplication(LegacyApp);
                TypedValue[]? v = rb?.AsArray();
                if (v != null && v.Length >= 2 && v[1].Value is string text && !ElementStore.IsManaged(c))
                {
                    legacy.Add((id, RoadSpec.FromParameterString(text)));
                }
            }

            if (legacy.Count == 0)
            {
                return;
            }

            ElementType street = ctx.Catalog.RequireType(RoadElements.StreetType);
            foreach ((ObjectId id, RoadSpec spec) in legacy)
            {
                var c = (Curve)ctx.Tr.GetObject(id, OpenMode.ForWrite);
                c.XData = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, LegacyApp));
                PlacementCommands.ConvertCurves(ctx, street, new[] { id }, Params(spec));
            }

            ctx.Write("Osovine iz prve verzije (" + legacy.Count + ") pretvorene su u ulice.");
        }

        // ------------------------------------------------------------------ drawing helpers

        internal static Hatch RegionHatch(RoadRegion region, double k)
        {
            var h = new Hatch();
            h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            h.Associative = false;
            (Point2dCollection v, DoubleCollection b) = LoopData(region.Outer, k);
            h.AppendLoop(HatchLoopTypes.Polyline | HatchLoopTypes.External, v, b);
            foreach (RoadLoop hole in region.Holes)
            {
                (Point2dCollection hv, DoubleCollection hb) = LoopData(hole, k);
                h.AppendLoop(HatchLoopTypes.Polyline, hv, hb);
            }

            h.EvaluateHatch(true);
            return h;
        }

        private static (Point2dCollection, DoubleCollection) LoopData(RoadLoop loop, double k)
        {
            var v = new Point2dCollection();
            var b = new DoubleCollection();
            for (int i = 0; i < loop.Points.Count; i++)
            {
                v.Add(new Point2d(loop.Points[i].X * k, loop.Points[i].Y * k));
                b.Add(loop.Bulges[i]);
            }

            v.Add(new Point2d(loop.Points[0].X * k, loop.Points[0].Y * k));
            b.Add(0);
            return (v, b);
        }

        internal static Polyline LoopPolyline(RoadLoop loop, double k)
        {
            var pl = new Polyline();
            for (int i = 0; i < loop.Points.Count; i++)
            {
                pl.AddVertexAt(i, new Point2d(loop.Points[i].X * k, loop.Points[i].Y * k), loop.Bulges[i], 0, 0);
            }

            pl.Closed = true;
            return pl;
        }

        internal static ObjectId RoadLayer(CommandContext ctx) => ctx.Svc.Layers.Ensure(new LayerDefinition
        {
            Key = "roads_network",
            Name = LayerName,
            Color = 7,
            Plot = true,
            Description = "Vanjsko uređenje PRO – saobraćajnice (kolovoz, staze, trotoari, ivičnjaci, oznake)",
        });

        // ------------------------------------------------------------------ input and units

        /// <summary>An empty drawing without a project gets the road scale 1 m = 100 cm (drawing unit centimetre).</summary>
        private static void EnsureUnits(CommandContext ctx)
        {
            // a drawing that already has elements keeps its scale (they were drawn in it)
            if (ProjectStore.Read(ctx.Db, ctx.Tr) != null || ctx.Svc.ReadAll().Any(m => m.Element != null))
            {
                return;
            }

            ctx.Settings.DrawingUnit = "cm";
            ctx.Db.Insunits = UnitsValue.Centimeters;
            ctx.SaveSettings();
            ctx.Write("Crtež još nema projekta: postavljeno je mjerilo 1 m = 100 cm (jedinica crteža cm). Promjena: Postavke (SDPSETTINGS).");
        }

        private static string UnitText(CommandContext ctx) => ctx.Settings.DrawingUnit + " (1 m = " + Bs.Num(ctx.K, ctx.K < 1 ? 3 : 0) + " " + ctx.Settings.DrawingUnit + ")";

        /// <summary>The same questions as the window, in the command line (scripts).</summary>
        private static RoadSpec AskText(CommandContext ctx, RoadSpec s)
        {
            var r = s.CloneParameters();
            r.OneWay = ctx.Keyword("Smjer [Dvosmjerna/Jednosmjerna]", new[] { "Two|Dvosmjerna", "One|Jednosmjerna" }, s.OneWay ? "One" : "Two") == "One";
            if (r.OneWay)
            {
                r.LanesRight = ctx.Integer("Broj traka (1–3)", s.LanesRight, 1);
            }
            else
            {
                r.LanesLeft = ctx.Integer("Broj traka lijevo (1–3)", s.LanesLeft, 1);
                r.LanesRight = ctx.Integer("Broj traka desno (1–3)", s.LanesRight, 1);
            }

            r.LaneWidth = ctx.Number("Širina saobraćajne trake (m)", s.LaneWidth);
            r.SidewalkLeft = ctx.Number("Trotoar lijevo (m, 0 = nema)", s.SidewalkLeft, false, true);
            r.SidewalkRight = ctx.Number("Trotoar desno (m, 0 = nema)", s.SidewalkRight, false, true);
            r.BikeLeft = ctx.Number("Biciklistička staza lijevo (m, 0 = nema)", s.BikeLeft, false, true);
            r.BikeRight = ctx.Number("Biciklistička staza desno (m, 0 = nema)", s.BikeRight, false, true);
            r.CornerRadius = ctx.Number("Radijus ivičnjaka na raskrsnicama (m)", s.CornerRadius);
            r.Arrows = ctx.Keyword("Strelice smjera [Da/Ne]", new[] { "Yes|Da", "No|Ne" }, s.Arrows ? "Yes" : "No") == "Yes";
            return r;
        }

        internal static string Describe(RoadSpec s)
        {
            string lanes = s.OneWay
                ? "jednosmjerna, " + Bs.Count(s.TotalLanes, "traka", "trake", "traka")
                : "dvosmjerna, " + s.LanesLeft + " + " + Bs.Count(s.LanesRight, "traka", "trake", "traka");
            return lanes + " × " + Bs.Meters(s.LaneWidth) + ", trotoari " + Bs.Num(s.SidewalkLeft) + " / " + Bs.Num(s.SidewalkRight) + " m, biciklističke staze " +
                   Bs.Num(s.BikeLeft) + " / " + Bs.Num(s.BikeRight) + " m, radijus ivičnjaka " + Bs.Meters(s.CornerRadius) + (s.Arrows ? ", strelice svakih " + Bs.Num(s.ArrowSpacing, 0) + " m" : ", bez strelica") +
                   Extras(s);
        }

        private static string Extras(RoadSpec s)
        {
            string Side(bool l, bool r) => l && r ? "obje strane" : l ? "lijevo" : "desno";
            string P(RoadParking p) => p == RoadParking.Parallel ? "paralelni" : "okomiti";
            var parts = new List<string>();
            if (s.ParkingLeft != RoadParking.None)
            {
                parts.Add(P(s.ParkingLeft) + " parking lijevo");
            }

            if (s.ParkingRight != RoadParking.None)
            {
                parts.Add(P(s.ParkingRight) + " parking desno");
            }

            if (s.TreesLeft || s.TreesRight)
            {
                parts.Add("drvored " + Side(s.TreesLeft, s.TreesRight) + " svakih " + Bs.Num(s.TreeSpacing, 0) + " m");
            }

            if (s.LightsLeft || s.LightsRight)
            {
                parts.Add("rasvjeta " + Side(s.LightsLeft, s.LightsRight) + " svakih " + Bs.Num(s.LightSpacing, 0) + " m");
            }

            return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
        }

        /// <summary>Base elevation of the roads (m above sea level) and the terrain mode: flat or uneven.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPVISINECESTA", CommandFlags.Modal)]
        public void RoadLevelBase() => Guarded(() => CommandContext.Run("SDPVISINECESTA", ctx =>
        {
            RoadLevelSettings s = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
            var form = new Form("Visine saobraćajnica", null, "Ravan teren: sve saobraćajnice su na jednoj visini. Neravan: to je osnovna visina, a dijelovi saobraćajnica dobijaju visine iz kota (Kota saobraćajnice) ili pri crtanju osovine.");
            form.Choice("mode", "Teren", new[] { "Ravan|Potpuno ravan", "Neravan" }, s.Flat ? "Ravan" : "Neravan");
            form.Number("base", "Visina / osnovna visina saobraćajnica (m n.v.)", s.Base, null, null, null, null, true, true);
            FormValues fv = ctx.Ask(form);
            s.Flat = fv.Choice("mode") == "Ravan";
            s.Base = fv.Number("base");
            s.Write(ctx.Db, ctx.Tr);
            ctx.Write(s.Flat
                ? "Potpuno ravan teren: sve saobraćajnice su na " + Bs.Num(s.Base, 2) + " m n.v."
                : "Neravan teren: osnovna visina " + Bs.Num(s.Base, 2) + " m n.v.; visine dijelova saobraćajnica zadajte kotama (Kota saobraćajnice), npr. −1,00 znači " + Bs.Num(s.Base - 1, 2) + " m n.v.");
            Rebuild(ctx, true);
        }));

        /// <summary>
        /// Elevation mark on a road: height relative to the base elevation of the roads (the whole width of the road at
        /// that place, with the sidewalks and bike lanes). Heights are linear between the marks of a road.
        /// </summary>
        [CommandMethod("SITEDESIGNPRO", "SDPKOTACESTE", CommandFlags.Modal)]
        public void RoadLevelMark() => Guarded(() => CommandContext.Run("SDPKOTACESTE", ctx =>
        {
            RoadLevelSettings s = RoadLevelSettings.Read(ctx.Db, ctx.Tr);
            if (!s.Defined)
            {
                ctx.Write("Osnovna visina saobraćajnica još nije zadana; zadajte je sada (može se promijeniti s Visine saobraćajnica).");
                s.Flat = false;
                s.Base = ctx.Number("Osnovna visina saobraćajnica (m n.v.)", 0, true, true);
                s.Write(ctx.Db, ctx.Tr);
            }
            else if (s.Flat)
            {
                s.Flat = false;
                s.Write(ctx.Db, ctx.Tr);
                ctx.Write("Teren je prebačen na neravan: kote određuju visine saobraćajnica.");
            }

            ElementType type = ctx.Catalog.RequireType(RoadElements.LevelMarkType);
            double last = double.TryParse(UI.Preferences.Current.Default("roadLevel", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lv) ? lv : 0;
            while (true)
            {
                Point3d? at = ctx.Point("Mjesto kote na saobraćajnici (Enter za kraj)", null, true);
                if (!at.HasValue)
                {
                    break;
                }

                double value = Relative(ctx, ctx.Number("Visina u odnosu na osnovnu " + Bs.Num(s.Base, 2) + " m n.v. (npr. -1,00 ili 5,00)", last, true, true), s.Base);
                last = value;
                UI.Preferences.Current.RememberDefault("roadLevel", value.ToString(CultureInfo.InvariantCulture));
                // a mark already there (e.g. from the heights typed while drawing the axis) gets the new height,
                // instead of a second mark with another height at the same point
                ManagedElement? there = ctx.Svc.ReadAll().FirstOrDefault(m => m.Element != null && !m.IsCopy && m.Element.TypeId == RoadElements.LevelMarkType &&
                    m.Element.Geometry is PointGeometry pg && Math.Abs(pg.Position.X - at.Value.X) < 0.1 * ctx.K && Math.Abs(pg.Position.Y - at.Value.Y) < 0.1 * ctx.K);
                if (there != null)
                {
                    SiteElement old = there.Element!;
                    var changed = new SiteElement(old.Id, old.TypeId, old.Geometry)
                    {
                        Name = old.Name,
                        Label = old.Label,
                        Parameters = old.Parameters.Clone(),
                        Custom = old.Custom.Clone(),
                        Properties = new SortedDictionary<string, string>(old.Properties, StringComparer.Ordinal),
                        Revision = old.Revision,
                        SourceHandle = old.SourceHandle,
                        AssetId = old.AssetId,
                    };
                    changed.Parameters["level"] = ParamValue.Of(value);
                    ctx.Svc.Update(there, changed);
                    ctx.Write("Postojeća kota na tom mjestu promijenjena: " + LevelText(value) + " = " + Bs.Num(s.Base + value, 2) + " m n.v.");
                    continue;
                }

                SiteElement e = ctx.NewElement(type, new PointGeometry(new Vec3(at.Value.X, at.Value.Y, 0), 0), ctx.ExistingElements());
                e.Parameters["level"] = ParamValue.Of(value);
                ctx.Svc.Create(e);
                ctx.Write("Kota " + LevelText(value) + " = " + Bs.Num(s.Base + value, 2) + " m n.v.");
            }

            Rebuild(ctx, false);
        }));

        /// <summary>
        /// Rampa za invalide: a 120 cm ramp where the user clicks (on the sidewalk: that side; on the carriageway: both
        /// sides). The ramp is kept as a small blue mark; erasing the mark removes the ramp.
        /// </summary>
        [CommandMethod("SITEDESIGNPRO", "SDPRAMPAINVALIDI", CommandFlags.Modal)]
        public void AccessibleRamp() => Guarded(() => CommandContext.Run("SDPRAMPAINVALIDI", ctx =>
        {
            ElementType type = ctx.Catalog.RequireType(RoadElements.RampMarkType);
            int n = 0;
            while (true)
            {
                Point3d? at = ctx.Point("Sredina rampe: na trotoaru (ta strana) ili na kolovozu (obje strane), Enter za kraj", null, true);
                if (!at.HasValue)
                {
                    break;
                }

                SiteElement e = ctx.NewElement(type, new PointGeometry(new Vec3(at.Value.X, at.Value.Y, 0), 0), ctx.ExistingElements());
                ctx.Svc.Create(e);
                n++;
            }

            if (n > 0)
            {
                RebuildNow(ctx);
                ctx.Write("Dodano rampi za invalide: " + n + ". Rampa se uklanja brisanjem njene plave oznake.");
            }
        }));

        /// <summary>Relative height as written above the line of the symbol: +5,00 / −1,00 / ±0,00.</summary>
        internal static string LevelText(double v) => Math.Abs(v) < 0.005 ? "±0,00" : (v > 0 ? "+" : "−") + Bs.Num(Math.Abs(v), 2);

        internal static void Guarded(Action body)
        {
            try
            {
                Busy = true;
                body();
            }
            finally
            {
                Busy = false;
            }
        }
    }

    /// <summary>
    /// Shows the radius of a kerb or carriageway-edge arc (actual and effective) and the cross-section of a road axis
    /// in the cursor tooltip, and redraws the roads after their axes were moved, stretched, copied or erased.
    /// </summary>
    internal static class RoadWatcher
    {
        private static readonly HashSet<Database> Dirty = new HashSet<Database>();
        private static readonly HashSet<string> UndoCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "U", "UNDO", "REDO", "MREDO", "OOPS" };
        private static string? running;

        public static void Attach(Document doc)
        {
            doc.Editor.PointMonitor += OnPointMonitor;
            Database db = doc.Database;
            db.ObjectModified += (s, e) => Touched(db, e.DBObject);
            db.ObjectAppended += (s, e) => Touched(db, e.DBObject);
            db.ObjectErased += (s, e) => Touched(db, e.DBObject);
            doc.CommandWillStart += (s, e) => running = e.GlobalCommandName;
            doc.CommandEnded += (s, e) => running = null;
            doc.CommandCancelled += (s, e) => running = null;
            doc.CommandFailed += (s, e) => running = null;
        }

        private static void Touched(Database db, DBObject o)
        {
            try
            {
                // the road commands redraw themselves; undo restores the drawn roads together with the axes
                if (RoadCommands.Busy || (running != null && (UndoCommands.Contains(running) || running.StartsWith("SDPCESTE", StringComparison.OrdinalIgnoreCase))))
                {
                    return;
                }

                if (o is not Entity ent)
                {
                    return;
                }

                // a street, a road or a pedestrian crossing was added, changed, moved, copied or erased
                (string Id, string Type)? key = ElementStore.ReadKey(ent);
                if (key.HasValue && RoadCommands.DrawsRoads(key.Value.Type))
                {
                    Dirty.Add(db);
                }
            }
            catch (System.Exception)
            {
                // reading XData of an object being erased can fail; it is not needed then
            }
        }

        /// <summary>Called on Idle: redraws roads of the active drawing once no command is running.</summary>
        public static void OnIdle(object? sender, EventArgs e)
        {
            Document? doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null || !Dirty.Contains(doc.Database) || !string.IsNullOrEmpty(doc.CommandInProgress))
            {
                return;
            }

            Dirty.Remove(doc.Database);
            doc.SendStringToExecute("_.SDPCESTEAUTO ", true, false, false);
        }

        private static void OnPointMonitor(object? sender, PointMonitorEventArgs e)
        {
            try
            {
                FullSubentityPath[] paths = e.Context.GetPickedEntities();
                if (paths == null || paths.Length == 0 || sender is not Editor ed)
                {
                    return;
                }

                ObjectId[] ids = paths[0].GetObjectIds();
                if (ids.Length == 0)
                {
                    return;
                }

                Database db = ed.Document.Database;
                using Transaction tr = db.TransactionManager.StartOpenCloseTransaction();
                if (tr.GetObject(ids[0], OpenMode.ForRead) is Entity ent)
                {
                    string? tip = Tip(ent, e.Context.ComputedPoint, db, tr);
                    if (tip != null)
                    {
                        e.AppendToolTipText(tip);
                    }
                }

                tr.Commit();
            }
            catch (System.Exception)
            {
                // a tooltip must never disturb the cursor
            }
        }

        private static string? Tip(Entity ent, Point3d at, Database db, Transaction tr)
        {
            (string Id, string Type)? key = ElementStore.ReadKey(ent);
            if (key.HasValue && key.Value.Type == RoadElements.StreetType && ElementStore.Read(ent, tr) is ElementRecord rec)
            {
                ElementType street = AcadEnv.Catalog.RequireType(RoadElements.StreetType);
                var probe = new SiteElement(rec.Id, rec.TypeId, new PathGeometry(new Ring(new List<Vec3> { new Vec3(0, 0, 0), new Vec3(1, 0, 0) }), false)) { Parameters = rec.Parameters };
                RoadSpec? spec = RoadElements.Spec(probe, street);
                return spec == null ? null : "Ulica " + rec.Label + ": " + RoadCommands.Describe(spec) + ".\nIzmjena: Uredi ulicu (SDPULICAUREDI) ili paleta Svojstva.";
            }

            (string OwnerId, string Role)? aux = ElementStore.ReadAux(ent);
            if (!aux.HasValue || aux.Value.OwnerId != RoadCommands.NetOwner)
            {
                return null;
            }

            string[] parts = aux.Value.Role.Split(':');
            bool line = parts[0] == "rub";
            if ((!line && parts[0] != "povrsina") || parts.Length < 2)
            {
                return null;
            }

            int level = int.Parse(parts[1], CultureInfo.InvariantCulture);
            double bike = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 0;
            double actual = parts.Length > 3 ? double.Parse(parts[3], CultureInfo.InvariantCulture) : 0;
            double k = ProjectStore.ReadOrDefault(db, tr).Scale.DrawingUnitsPerMeter;
            double? radius = null;
            if (ent is Polyline pl)
            {
                Point3d close = pl.GetClosestPointTo(at, false);
                int seg = Math.Min((int)Math.Floor(pl.GetParameterAtPoint(close)), pl.NumberOfVertices - 1);
                if (Math.Abs(pl.GetBulgeAt(seg)) > 1e-9)
                {
                    radius = pl.GetArcSegment2dAt(seg).Radius / k;
                }
            }
            else if (ent is Hatch h)
            {
                // hatch of a band: the arc of its boundary nearest to the cursor, if it is within 2 m
                var p = new Point2d(at.X, at.Y);
                double best = 2.0 * k;
                for (int i = 0; i < h.NumberOfLoops; i++)
                {
                    HatchLoop loop = h.GetLoopAt(i);
                    if (!loop.IsPolyline)
                    {
                        continue;
                    }

                    BulgeVertexCollection v = loop.Polyline;
                    for (int j = 0; j < v.Count - 1; j++)
                    {
                        if (Math.Abs(v[j].Bulge) < 1e-9)
                        {
                            continue;
                        }

                        var arc = new CircularArc2d(v[j].Vertex, v[j + 1].Vertex, v[j].Bulge, false);
                        double d = arc.GetDistanceTo(p);
                        if (d < best)
                        {
                            best = d;
                            radius = arc.Radius / k;
                        }
                    }
                }
            }

            if (!radius.HasValue)
            {
                return null;
            }

            double r = radius.Value;
            if (!line)
            {
                // which edge of the band the arc is: the kerb line (carriageway edge) carries the actual radius
                string what = (RoadLevel)level switch
                {
                    RoadLevel.Carriageway => "Ivičnjak uz kolovoz",
                    RoadLevel.Kerb => "Ivičnjak 15 cm, stražnja strana",
                    RoadLevel.Bike => "Biciklistička staza",
                    RoadLevel.Sidewalk => "Trotoar",
                    _ => "Ivičnjak 10 cm",
                };
                string kind = Math.Abs(r - actual) < 0.05 ? " (ivičnjak – stvarni = efektivni radijus)" : string.Empty;
                return what + ": luk R = " + Bs.Meters(r) + kind + "\nRaskrsnice: radijus ivičnjaka " + Bs.Meters(actual) + " (efektivni = stvarni)";
            }

            switch ((RoadLevel)level)
            {
                case RoadLevel.Carriageway:
                    return "Ivičnjak uz kolovoz: stvarni radijus R = " + Bs.Meters(r) + "\nEfektivni radijus (ivica kolovoza) = " + Bs.Meters(r);
                case RoadLevel.Kerb:
                    return "Ivičnjak 15 cm, stražnja strana: R = " + Bs.Meters(r);
                case RoadLevel.Bike:
                    return "Vanjska ivica biciklističke staze: R = " + Bs.Meters(r);
                case RoadLevel.Sidewalk:
                    return "Vanjska ivica trotoara: R = " + Bs.Meters(r);
                default:
                    return "Ivičnjak 10 cm uz trotoar: R = " + Bs.Meters(r);
            }
        }
    }
}
