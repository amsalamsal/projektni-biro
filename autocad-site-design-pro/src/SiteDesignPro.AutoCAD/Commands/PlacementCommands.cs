using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SiteDesignPro.AutoCAD.Data;
using SiteDesignPro.AutoCAD.UI;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Layout;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Text;
using SiteDesignPro.Core.Validation;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace SiteDesignPro.AutoCAD.Commands
{
    /// <summary>Drag preview of a symbol block while picking the insertion point (native snaps, ortho, polar).</summary>
    internal sealed class PlacementJig : EntityJig
    {
        private Point3d position;

        public PlacementJig(BlockReference br)
            : base(br)
        {
            position = br.Position;
        }

        public Point3d Position => position;

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            var o = new JigPromptPointOptions("\nTačka umetanja [Enter za kraj]: ")
            {
                UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted,
            };
            PromptPointResult r = prompts.AcquirePoint(o);
            if (r.Status != PromptStatus.OK)
            {
                return SamplerStatus.Cancel;
            }

            if (r.Value.DistanceTo(position) < 1e-9)
            {
                return SamplerStatus.NoChange;
            }

            position = r.Value;
            return SamplerStatus.OK;
        }

        protected override bool Update()
        {
            ((BlockReference)Entity).Position = position;
            return true;
        }
    }

    /// <summary>Rubber-band preview of a polyline being drawn point by point; keywords [Zatvori/Ponisti], Enter ends.</summary>
    /// <summary>One line of a preview drawn while a point is being picked (drawing units; arcs as bulges).</summary>
    internal sealed class PreviewShape
    {
        public List<Point2d> Points { get; } = new List<Point2d>();

        public List<double> Bulges { get; } = new List<double>();

        public bool Closed { get; set; }

        public short Color { get; set; } = 7;

        public static void Draw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw, List<PreviewShape> shapes)
        {
            foreach (PreviewShape shape in shapes)
            {
                if (shape.Points.Count < 2)
                {
                    continue;
                }

                using (var pl = new Polyline())
                {
                    for (int i = 0; i < shape.Points.Count; i++)
                    {
                        pl.AddVertexAt(i, shape.Points[i], i < shape.Bulges.Count ? shape.Bulges[i] : 0, 0, 0);
                    }

                    pl.Closed = shape.Closed;
                    pl.ColorIndex = shape.Color;
                    draw.Geometry.Draw(pl);
                }
            }
        }

        /// <summary>The shapes for a cursor position; a preview that cannot be built is simply not shown.</summary>
        public static List<PreviewShape> Build<T>(Func<T, List<PreviewShape>>? preview, T at)
        {
            if (preview == null)
            {
                return new List<PreviewShape>();
            }

            try
            {
                return preview(at) ?? new List<PreviewShape>();
            }
            catch (System.Exception)
            {
                return new List<PreviewShape>();
            }
        }
    }

    /// <summary>One point picked with a live preview of what it will make (the outline of a ramp, a street…).</summary>
    internal sealed class PreviewJig : DrawJig
    {
        private readonly string message;
        private readonly Point3d? basePoint;
        private readonly bool allowNone;
        private readonly Func<Point3d, List<PreviewShape>> preview;
        private List<PreviewShape> shapes = new List<PreviewShape>();
        private bool has;

        public PreviewJig(string message, Point3d? basePoint, bool allowNone, Func<Point3d, List<PreviewShape>> preview)
        {
            this.message = message;
            this.basePoint = basePoint;
            this.allowNone = allowNone;
            this.preview = preview;
        }

        public Point3d Current { get; private set; }

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            var o = new JigPromptPointOptions("\n" + message + ": ")
            {
                UserInputControls = UserInputControls.Accept3dCoordinates | (allowNone ? UserInputControls.NullResponseAccepted : 0),
            };
            if (basePoint.HasValue)
            {
                o.UseBasePoint = true;
                o.BasePoint = basePoint.Value;
            }

            PromptPointResult r = prompts.AcquirePoint(o);
            if (r.Status == PromptStatus.Cancel || r.Status == PromptStatus.Error)
            {
                return SamplerStatus.Cancel;
            }

            if (r.Status != PromptStatus.OK)
            {
                return SamplerStatus.OK;
            }

            if (has && r.Value.DistanceTo(Current) < 1e-9)
            {
                return SamplerStatus.NoChange;
            }

            Current = r.Value;
            has = true;
            shapes = PreviewShape.Build(preview, Current);
            return SamplerStatus.OK;
        }

        protected override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw)
        {
            if (basePoint.HasValue && has)
            {
                draw.Geometry.WorldLine(basePoint.Value, Current);
            }

            PreviewShape.Draw(draw, shapes);
            return true;
        }
    }

    internal sealed class PolylineJig : DrawJig
    {
        private readonly Func<List<Point3d>, List<PreviewShape>>? preview;
        private List<PreviewShape> shapes = new List<PreviewShape>();
        private readonly List<Point3d> fixedPoints;
        private Point3d current;
        private bool snapped;
        private double snapSize;

        public PolylineJig(List<Point3d> points, Func<List<Point3d>, List<PreviewShape>>? preview = null)
        {
            fixedPoints = points;
            current = points[points.Count - 1];
            this.preview = preview;
        }

        public Point3d Current => current;

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            bool canClose = fixedPoints.Count >= 3;
            var o = new JigPromptPointOptions
            {
                UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted,
                UseBasePoint = true,
                BasePoint = fixedPoints[fixedPoints.Count - 1],
            };
            if (canClose)
            {
                o.SetMessageAndKeywords("\nSljedeća tačka [Zatvori/Ponisti] <kraj>: ", "Close Undo");
            }
            else
            {
                o.SetMessageAndKeywords("\nSljedeća tačka [Ponisti] <kraj>: ", "Undo");
            }

            PromptPointResult r = prompts.AcquirePoint(o);
            if (r.Status == PromptStatus.Cancel || r.Status == PromptStatus.Error)
            {
                return SamplerStatus.Cancel;
            }

            if (r.Status != PromptStatus.OK)
            {
                return SamplerStatus.OK; // keyword or Enter: ends this Drag, the caller reads the status
            }

            // Like PLINE: near the start point the cursor snaps to it (square marker); a click there closes the polyline.
            Point3d value = r.Value;
            bool snap = false;
            snapSize = SnapTolerance();
            if (canClose && snapSize > 0 && value.DistanceTo(fixedPoints[0]) < snapSize)
            {
                value = fixedPoints[0];
                snap = true;
            }

            if (value.DistanceTo(current) < 1e-9 && snap == snapped)
            {
                return SamplerStatus.NoChange;
            }

            current = value;
            snapped = snap;
            if (preview != null)
            {
                var all = new List<Point3d>(fixedPoints) { current };
                shapes = PreviewShape.Build(preview, all);
            }

            return SamplerStatus.OK;
        }

        /// <summary>About 12 screen pixels expressed in drawing units (0 if it cannot be determined).</summary>
        private static double SnapTolerance()
        {
            try
            {
                double viewHeight = Convert.ToDouble(AcApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture);
                var screen = (Point2d)AcApp.GetSystemVariable("SCREENSIZE");
                return screen.Y > 0 ? 12.0 * viewHeight / screen.Y : 0;
            }
            catch (System.Exception)
            {
                return 0;
            }
        }

        protected override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw)
        {
            for (int i = 1; i < fixedPoints.Count; i++)
            {
                draw.Geometry.WorldLine(fixedPoints[i - 1], fixedPoints[i]);
            }

            Point3d last = fixedPoints[fixedPoints.Count - 1];
            draw.Geometry.WorldLine(last, current);
            PreviewShape.Draw(draw, shapes);
            if (snapped && snapSize > 0)
            {
                double h = snapSize / 2;
                Point3d c = fixedPoints[0];
                var a = new Point3d(c.X - h, c.Y - h, c.Z);
                var b = new Point3d(c.X + h, c.Y - h, c.Z);
                var d = new Point3d(c.X + h, c.Y + h, c.Z);
                var e = new Point3d(c.X - h, c.Y + h, c.Z);
                draw.Geometry.WorldLine(a, b);
                draw.Geometry.WorldLine(b, d);
                draw.Geometry.WorldLine(d, e);
                draw.Geometry.WorldLine(e, a);
            }

            return true;
        }
    }

    /// <summary>Element placement, drawing, conversion, editing, selection and layout tools.</summary>
    public sealed class PlacementCommands
    {
        /// <summary>Places point elements with a live symbol preview; repeats until Enter.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPPLACE", CommandFlags.Modal)]
        public void Place() => Place("SDPPLACE", ctx => ctx.ChooseType("Tip elementa", null));

        private static void Place(string command, Func<CommandContext, ElementType> choose)
        {
            ElementType? drawType = null;
            CommandContext.Run(command, ctx =>
            {
                ElementType type = choose(ctx);
                if (type.Geometry != GeometryKind.Point)
                {
                    ctx.Write(type.Name + " se crta kao " + (type.Geometry == GeometryKind.Path ? "trasa" : "površina") + " (SDPDRAW).");
                    drawType = type;
                    return;
                }

                ParameterSet parameters = type.CreateDefaultParameters();
                if (type.Parameter(TrafficSigns.Parameter) != null && !ChooseSign(ctx, parameters))
                {
                    return;
                }

                List<SiteElement> existing = ctx.ExistingElements();
                int placed = 0;
                double rotation = 0;
                ObjectId block = ctx.Svc.SymbolBlockFor(type, parameters);
                while (true)
                {
                    // the preview reference is not database resident; the element is created after the pick
                    using var preview = new BlockReference(Point3d.Origin, block) { Rotation = rotation };
                    var jig = new PlacementJig(preview);
                    PromptResult r = ctx.Ed.Drag(jig);
                    if (r.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    rotation = ctx.Angle("Rotacija <" + CommandContext.F(rotation * 180 / Math.PI, 1) + "°>", jig.Position, rotation);
                    SiteElement element = ctx.NewElement(type, new PointGeometry(new Vec3(jig.Position.X, jig.Position.Y, jig.Position.Z), rotation), existing);
                    element.Parameters = parameters.Clone();
                    ctx.Svc.Create(element);
                    existing.Add(element);
                    placed++;
                    ctx.Tr.TransactionManager.QueueForGraphicsFlush();
                }

                TrafficSign? sign = TrafficSigns.Find(parameters.Text(TrafficSigns.Parameter));
                ctx.Write("Postavljeno: " + placed + " × " + type.Name + (sign != null ? " – " + sign.Name : string.Empty) + ".");
            });
            if (drawType != null)
            {
                DrawInteractive(drawType);
            }
        }

        /// <summary>
        /// The sign for a traffic-sign element: the picture list when someone is at the keyboard, otherwise the sign's id
        /// or name typed at the command line. False when nothing is chosen.
        /// </summary>
        internal static bool ChooseSign(CommandContext ctx, ParameterSet parameters)
        {
            string current = parameters.Text(TrafficSigns.Parameter, TrafficSigns.None);
            string? id = CommandContext.Interactive ? TrafficSignPicker.Pick(current == TrafficSigns.None ? null : current) : null;
            if (id == null && !CommandContext.Interactive)
            {
                string typed = ctx.Text("Znak (naziv ili oznaka)", string.Empty).Trim();
                id = TrafficSigns.All.FirstOrDefault(s => s.Id == typed || string.Equals(s.Name, typed, StringComparison.OrdinalIgnoreCase))?.Id;
            }

            TrafficSign? sign = TrafficSigns.Find(id);
            if (sign == null)
            {
                ctx.Write("Znak nije odabran.");
                return false;
            }

            TrafficSigns.Apply(sign, parameters);
            ctx.Write("Znak: " + sign.Name + " (" + TrafficSigns.GroupName(sign.Group) + ").");
            return true;
        }

        /// <summary>Places traffic signs chosen from the picture list (the same signs as the SketchUp models).</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPZNAK", CommandFlags.Modal)]
        public void PlaceSign() => Place("SDPZNAK", ctx => ctx.Catalog.RequireType(TrafficSigns.TypeId));

        /// <summary>Changes the sign of the selected traffic-sign elements, chosen from the picture list.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPZNAKPROMIJENI", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void ChangeSign()
        {
            CommandContext.Run("SDPZNAKPROMIJENI", ctx =>
            {
                List<ManagedElement> picked = ctx.SelectElements("Odaberite saobraćajne znakove", false, m => m.Element?.TypeId == TrafficSigns.TypeId && !m.IsCopy);
                if (picked.Count == 0)
                {
                    ctx.Write("Među odabranim nema saobraćajnih znakova.");
                    return;
                }

                ParameterSet first = picked[0].Element!.Parameters.Clone();
                if (!ChooseSign(ctx, first))
                {
                    return;
                }

                foreach (ManagedElement m in picked)
                {
                    SiteElement e = m.Element!;
                    ParameterSet p = e.Parameters.Clone();
                    TrafficSigns.Apply(TrafficSigns.Find(first.Text(TrafficSigns.Parameter))!, p);
                    e.Parameters = p;
                    ctx.Svc.Update(m, e);
                }

                ctx.Write("Promijenjeno: " + picked.Count + " znak(ova).");
            });
        }

        /// <summary>Draws a path or area element with native PLINE / RECTANG, a picked boundary or selected curves.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPDRAW", CommandFlags.Modal)]
        public void DrawCommand()
        {
            ElementType? type = null;
            CommandContext.Run("SDPDRAW", ctx => type = ctx.ChooseType("Tip elementa", null, GeometryKind.Path, GeometryKind.Polygon));
            if (type != null)
            {
                DrawInteractive(type);
            }
        }

        /// <summary>Polyline by points: Enter ends, [Zatvori] closes, [Ponisti] removes the last point.</summary>
        internal static ObjectId DrawPolyline(CommandContext ctx, bool closeArea) => DrawPolyline(ctx, closeArea, null);

        /// <summary>The same with a live preview of what the polyline will make (e.g. the street along it).</summary>
        internal static ObjectId DrawPolyline(CommandContext ctx, bool closeArea, Func<List<Point3d>, List<PreviewShape>>? preview)
        {
            var pts = new List<Point3d>();
            bool closed = false;
            Point3d? first = ctx.Point("Prva tačka");
            if (first == null)
            {
                return ObjectId.Null;
            }

            pts.Add(first.Value);
            while (true)
            {
                // A jig redraws the whole polyline on every refresh, so it survives zoom, pan and regen
                // (Editor.DrawVector is transient graphics and disappears on the first regen).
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
                    // clicking the start point closes the polyline
                    closed = true;
                    break;
                }

                if (p.DistanceTo(pts[pts.Count - 1]) > 1e-9)
                {
                    pts.Add(p);
                }
            }

            int needed = closeArea ? 3 : 2;
            if (pts.Count < needed)
            {
                ctx.Write(closeArea ? "Za površinu su potrebne najmanje 3 tačke." : "Za trasu su potrebne najmanje 2 tačke.");
                return ObjectId.Null;
            }

            return AddPolyline(ctx, pts, closed || closeArea);
        }

        private static ObjectId DrawRectangle(CommandContext ctx)
        {
            Point3d? a = ctx.Point("Prvi ugao pravougaonika");
            if (a == null)
            {
                return ObjectId.Null;
            }

            PromptPointResult r = ctx.Ed.GetCorner(new PromptCornerOptions("\nSuprotni ugao", a.Value.TransformBy(ctx.Ed.CurrentUserCoordinateSystem.Inverse())));
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            // corners in UCS so the rectangle follows the current UCS like RECTANG
            Matrix3d ucs = ctx.Ed.CurrentUserCoordinateSystem;
            Point3d p1 = a.Value.TransformBy(ucs.Inverse());
            Point3d p3 = r.Value;
            var pts = new List<Point3d>
            {
                p1.TransformBy(ucs),
                new Point3d(p3.X, p1.Y, p1.Z).TransformBy(ucs),
                new Point3d(p3.X, p3.Y, p1.Z).TransformBy(ucs),
                new Point3d(p1.X, p3.Y, p1.Z).TransformBy(ucs),
            };
            if (pts[0].DistanceTo(pts[2]) < 1e-9)
            {
                return ObjectId.Null;
            }

            return AddPolyline(ctx, pts, true);
        }

        internal static ObjectId AddPolyline(CommandContext ctx, List<Point3d> pts, bool closed)
        {
            var pl = new Polyline();
            pl.SetDatabaseDefaults();
            Vector3d normal = Vector3d.ZAxis;
            Matrix3d toPlane = Matrix3d.WorldToPlane(new Plane(Point3d.Origin, normal));
            for (int i = 0; i < pts.Count; i++)
            {
                Point3d q = pts[i].TransformBy(toPlane);
                pl.AddVertexAt(i, new Point2d(q.X, q.Y), 0, 0, 0);
            }

            pl.Elevation = pts[0].Z;
            pl.Closed = closed;
            BlockTableRecord ms = ctx.Svc.ModelSpace(OpenMode.ForWrite);
            ObjectId id = ms.AppendEntity(pl);
            ctx.Tr.AddNewlyCreatedDBObject(pl, true);
            return id;
        }

        /// <summary>
        /// Interactive drawing: the user draws a polyline or rectangle with our own prompts (snaps and polar tracking
        /// work), picks inside a boundary or selects curves; the result is converted in a separate transaction.
        /// </summary>
        private static void DrawInteractive(ElementType type)
        {
            // One transaction for drawing the boundary and converting it: if the conversion fails, the boundary drawn
            // (or traced) here is rolled back with it instead of staying behind as a plain polyline.
            CommandContext.Run("SDPDRAW", ctx =>
            {
                Dictionary<string, ParamValue>? overrides = AskWidth(ctx, type);
                string method = type.Geometry == GeometryKind.Polygon
                    ? ctx.Keyword("Granica [POlilinija/PRavougaonik/Unutar/Odaberi]", new[] { "Polyline|POlilinija", "Rectangle|PRavougaonik", "Pick|Unutar", "Select|Odaberi" }, "Polyline")
                    : ctx.Keyword("Trasa [Polilinija/Odaberi]", new[] { "Polyline|Polilinija", "Select|Odaberi" }, "Polyline");
                var picked = new List<ObjectId>();
                if (method == "Select")
                {
                    picked.AddRange(SelectCurves(ctx));
                }
                else if (method == "Pick")
                {
                    while (ctx.Point("Kliknite unutar površine [Enter za kraj]", null, true) is Point3d inside)
                    {
                        DBObjectCollection found = ctx.Ed.TraceBoundary(inside, false);
                        Curve? outer = found.Cast<DBObject>().OfType<Curve>().OrderByDescending(c => c.GeometricExtents.MaxPoint.DistanceTo(c.GeometricExtents.MinPoint)).FirstOrDefault();
                        if (outer == null)
                        {
                            ctx.Write("Oko te tačke nije pronađena zatvorena granica.");
                            continue;
                        }

                        BlockTableRecord ms = ctx.Svc.ModelSpace(OpenMode.ForWrite);
                        picked.Add(ms.AppendEntity(outer));
                        ctx.Tr.AddNewlyCreatedDBObject(outer, true);
                    }
                }
                else
                {
                    // Drawn with our own prompts (no nested PLINE/RECTANG): Editor.Command inside a command fails with
                    // eInvalidInput on some AutoCAD versions and setups.
                    ObjectId drawn = method == "Rectangle" ? DrawRectangle(ctx) : DrawPolyline(ctx, type.Geometry == GeometryKind.Polygon);
                    if (drawn.IsNull)
                    {
                        ctx.Write("Ništa nije nacrtano.");
                        return;
                    }

                    picked.Add(drawn);
                }

                if (picked.Count > 0)
                {
                    ctx.Write("Napravljeno: " + ConvertCurves(ctx, type, picked, overrides) + " × " + type.Name + ".");
                }
            });
        }

        /// <summary>Converts existing lines, arcs, circles and polylines into managed elements.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPCONVERT", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void ConvertCommand() => CommandContext.Run("SDPCONVERT", ctx =>
        {
            List<ObjectId> curves = SelectCurves(ctx);
            ElementType type = ctx.ChooseType("Tip elementa za odabrane objekte", null, GeometryKind.Path, GeometryKind.Polygon);
            Dictionary<string, ParamValue>? overrides = AskWidth(ctx, type);
            ctx.Write("Pretvoreno objekata u " + type.Name + ": " + ConvertCurves(ctx, type, curves, overrides) + ".");
        });

        private static List<ObjectId> SelectCurves(CommandContext ctx)
        {
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE,LINE,ARC,CIRCLE") });
            PromptSelectionResult implied = ctx.Ed.SelectImplied();
            if (implied.Status == PromptStatus.OK)
            {
                return implied.Value.GetObjectIds().ToList();
            }

            PromptSelectionResult r = ctx.Ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\nOdaberite polilinije, linije, lukove ili krugove: " }, filter);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.Value.GetObjectIds().ToList();
        }

        /// <summary>
        /// Roads, paths and channels: asks their width right away (Enter keeps the last width used for that type), so
        /// it need not be changed afterwards with SDPEDIT. Null for types without a width.
        /// </summary>
        internal static Dictionary<string, ParamValue>? AskWidth(CommandContext ctx, ElementType type)
        {
            string? key = type.Geometry == GeometryKind.Path ? type.Builder.PolylineWidthParam : null;
            ParameterDefinition? def = key != null ? type.Parameter(key) : null;
            if (def == null || key != "width")
            {
                return null;
            }

            double fallback = def.Default.IsNull ? 1.0 : def.Default.AsNumber();
            double last = UI.Preferences.Current.LastWidth(type.Id) ?? fallback;
            double w = ctx.Number(def.Label + " (m)", last);
            UI.Preferences.Current.RememberWidth(type.Id, w);
            return new Dictionary<string, ParamValue> { [key] = ParamValue.Of(w) };
        }

        internal static int ConvertCurves(CommandContext ctx, ElementType type, IEnumerable<ObjectId> ids, IDictionary<string, ParamValue>? overrides = null)
        {
            List<SiteElement> existing = ctx.ExistingElements();
            int count = 0;
            foreach (ObjectId id in ids)
            {
                var entity = (Entity)ctx.Tr.GetObject(id, OpenMode.ForWrite);
                if (ElementStore.IsManaged(entity))
                {
                    ctx.Write("Objekat " + entity.Handle + " je već element; koristite SDPEDIT.");
                    continue;
                }

                ElementGeometry g;
                try
                {
                    g = ctx.Svc.ReadGeometry(entity, type.Geometry, string.Empty);
                }
                catch (InvalidOperationException ex)
                {
                    ctx.Write("Preskočeno " + entity.Handle + ": " + ex.Message + (type.Geometry == GeometryKind.Polygon ? " Zatvorite poliliniju (PEDIT > Close) ili koristite opciju Unutar." : string.Empty));
                    continue;
                }

                SiteElement element = ctx.NewElement(type, g, existing);
                if (overrides != null)
                {
                    foreach (KeyValuePair<string, ParamValue> kv in overrides)
                    {
                        element.Parameters[kv.Key] = kv.Value;
                    }
                }

                ValidationReport check = new ProjectValidator(ctx.Catalog, ctx.Settings.Checks).Validate(new[] { Core.Exchange.PackageWriter.ToPackageFrame(element, ctx.Settings) });
                foreach (ValidationIssue issue in check.Issues.Where(i => i.Severity == Severity.Error && i.Kind == IssueKind.GeometricError))
                {
                    ctx.Write("Upozorenje za " + element.Label + ": " + issue.Message + " " + issue.Resolution);
                }

                entity.Layer = ctx.Svc.Layers.Ensure(type.LayerKey);
                ElementStore.Write(entity, ctx.Svc.ToRecord(element), ctx.Tr);
                ctx.Svc.ApplyRepresentation(entity, element, type);
                existing.Add(element);
                count++;
            }

            return count;
        }

        /// <summary>Edits parameters, properties or the label of one or more elements of the same type.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPEDIT", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void Edit() => CommandContext.Run("SDPEDIT", ctx =>
        {
            List<ManagedElement> sel = ctx.SelectElements("Odaberite elemente za izmjenu", false, m => m.Element != null && m.Type != null && !m.IsCopy);
            if (sel.Count == 0)
            {
                ctx.Write("Nije odabran nijedan element koji se može mijenjati.");
                return;
            }

            int typeCount = sel.Select(m => m.Type!.Id).Distinct().Count();
            if (typeCount > 1)
            {
                ctx.Write("Odabrani elementi su različitih tipova; mijenjaju se samo zajednički parametri.");
            }

            ElementType type = sel[0].Type!;
            List<ParameterDefinition> shared = type.Parameters.Where(p => sel.All(m => m.Type!.Parameter(p.Key) != null)).ToList();
            if (CommandContext.UseDialogs)
            {
                EditInWindow(ctx, sel, type, shared, typeCount);
                return;
            }

            while (true)
            {
                SiteElement first = sel[0].Element!;
                string heading = typeCount > 1 ? Bs.T("Različiti tipovi ({0})", typeCount) : type.Name;
                ctx.Write(heading + (sel.Count > 1 ? " (" + Bs.Elements(sel.Count) + ")" : " " + first.Label) + ":");
                if (shared.Count == 0)
                {
                    ctx.Write("  Nema parametara zajedničkih svim odabranim tipovima; mogu se mijenjati oznaka i svojstva.");
                }

                int n = 0;
                foreach (ParameterDefinition p in shared)
                {
                    IEnumerable<string> values = sel.Select(m => ElementCatalog.FormatValue(p, m.Element!.Parameters.Contains(p.Key) ? m.Element.Parameters[p.Key] : p.Default, 3, ctx.Catalog)).Distinct();
                    ctx.Write("  P" + (++n).ToString(CultureInfo.InvariantCulture).PadRight(4) + p.Label.PadRight(44) + string.Join(" | ", values.Take(3)) + (values.Count() > 3 ? " | ..." : string.Empty));
                }

                string[] keys = shared.Select((p, i) => p.Key + "|P" + (i + 1).ToString(CultureInfo.InvariantCulture)).Concat(new[] { "Label|Oznaka", "Property|Svojstvo", "eXit|Izlaz" }).ToArray();
                string key = ctx.Keyword(shared.Count > 0 ? "Parametar za izmjenu [P1...P" + shared.Count + "/Oznaka/Svojstvo/Izlaz]" : "Izmjena [Oznaka/Svojstvo/Izlaz]", keys, "eXit");
                if (key == "eXit")
                {
                    break;
                }

                if (key == "Label")
                {
                    if (sel.Count > 1)
                    {
                        ctx.Write("Oznake su jedinstvene; odaberite jedan element ili koristite SDPNUMBER.");
                        continue;
                    }

                    first.Label = ctx.Text("Oznaka", first.Label ?? string.Empty, false);
                }
                else if (key == "Property")
                {
                    string pk = ctx.Text("Naziv svojstva (npr. botanicalName, manufacturer, notes)", null, false);
                    string pv = ctx.Text("Vrijednost (- za brisanje)", "-");
                    foreach (ManagedElement m in sel)
                    {
                        if (pv == "-")
                        {
                            m.Element!.Properties.Remove(pk);
                        }
                        else
                        {
                            m.Element!.Properties[pk] = pv;
                        }
                    }
                }
                else
                {
                    ParameterDefinition def = type.Parameter(key)!;
                    ParamValue current = first.Parameters.Contains(key) ? first.Parameters[key] : def.Default;
                    ParamValue value = AskValue(ctx, def, current);
                    foreach (ManagedElement m in sel)
                    {
                        m.Element!.Parameters[key] = value;
                    }
                }

                foreach (ManagedElement m in sel)
                {
                    ValidationReport check = new ProjectValidator(ctx.Catalog, ctx.Settings.Checks).Validate(new[] { Core.Exchange.PackageWriter.ToPackageFrame(m.Element!, ctx.Settings) });
                    ValidationIssue? err = check.Issues.FirstOrDefault(i => i.Severity == Severity.Error && i.Code.StartsWith("SDP-P", StringComparison.Ordinal));
                    if (err != null)
                    {
                        ctx.Write("Nije primijenjeno na " + m.Element!.Label + ": " + err.Message);
                        ManagedElement? fresh = ctx.Svc.Read((Entity)ctx.Tr.GetObject(m.ObjectId, OpenMode.ForRead));
                        m.Element = fresh?.Element;
                        continue;
                    }

                    ctx.Svc.Update(m, m.Element!);
                }

                sel = sel.Where(m => m.Element != null).ToList();
                if (sel.Count == 0)
                {
                    break;
                }
            }
        });

        /// <summary>
        /// SDPEDIT in one window: every parameter of the selected elements by group (values that differ between them
        /// show the first one), the label of a single element and a free property. Only what is changed is applied.
        /// </summary>
        private static void EditInWindow(CommandContext ctx, List<ManagedElement> sel, ElementType type, List<ParameterDefinition> shared, int typeCount)
        {
            SiteElement first = sel[0].Element!;
            string heading = typeCount > 1 ? Bs.T("Različiti tipovi ({0})", typeCount) : type.Name;
            var form = new Form("Izmjena – " + heading, null, sel.Count > 1
                ? Bs.Elements(sel.Count) + ": mijenja se samo ono što promijenite (različite vrijednosti prikazuju prvi element)."
                : first.Label + ": " + type.Name + ".");
            var initial = new Dictionary<string, string>(StringComparer.Ordinal);
            string? group = null;
            foreach (ParameterDefinition p in shared)
            {
                if (!string.Equals(p.Group, group, StringComparison.Ordinal) && !string.IsNullOrEmpty(p.Group))
                {
                    group = p.Group;
                    form.Header(p.Group);
                }

                ParamValue cur = first.Parameters.Contains(p.Key) ? first.Parameters[p.Key] : p.Default;
                bool differs = sel.Select(m => ElementCatalog.FormatValue(p, m.Element!.Parameters.Contains(p.Key) ? m.Element.Parameters[p.Key] : p.Default, 3, ctx.Catalog)).Distinct().Count() > 1;
                string label = p.Label + (p.Type == ParameterType.Length || p.Type == ParameterType.Number || p.Type == ParameterType.Angle ? " (" + p.DisplayUnit + ")" : string.Empty) + (differs ? " *" : string.Empty);
                string? hint = differs ? "Odabrani elementi imaju različite vrijednosti; prikazana je vrijednost prvog." : p.Description;
                switch (p.Type)
                {
                    case ParameterType.Bool:
                        form.Bool(p.Key, label, cur.AsBool(), hint);
                        break;
                    case ParameterType.Enum:
                        form.Choice(p.Key, label, p.Options.Select(o => o + "|" + ctx.Catalog.OptionLabel(o)).ToArray(), p.Options.Contains(cur.AsText()) ? cur.AsText() : p.Options.FirstOrDefault() ?? string.Empty, hint);
                        break;
                    case ParameterType.Integer:
                        form.Integer(p.Key, label, (int)cur.AsNumber(p.Min ?? 0), (int)(p.Min ?? int.MinValue / 2), p.Max.HasValue ? (int)p.Max.Value : (int?)null, hint);
                        break;
                    case ParameterType.Length:
                    case ParameterType.Number:
                    case ParameterType.Angle:
                        form.Number(p.Key, label, cur.IsNull ? (p.Min ?? 0) : cur.AsNumber(), p.Min, p.Max, hint, null, !p.Min.HasValue || p.Min.Value < 0, true);
                        break;
                    case ParameterType.Material:
                        {
                            string[] mats = ctx.Catalog.Materials.Select(m => m.Key + "|" + m.Name + " (" + m.Key + ")").ToArray();
                            string v = cur.AsText();
                            if (!ctx.Catalog.Materials.Any(m => m.Key == v))
                            {
                                mats = new[] { v + "|" + v }.Concat(mats).ToArray();
                            }

                            form.Choice(p.Key, label, mats, v, hint);
                            break;
                        }

                    default:
                        form.Text(p.Key, label, cur.IsNull ? string.Empty : cur.AsText(), hint);
                        break;
                }

                initial[p.Key] = form.Field(p.Key).Format();
            }

            form.Header("Oznaka i svojstva");
            if (sel.Count == 1)
            {
                form.Text("_label", "Oznaka", first.Label ?? string.Empty, null, null, false);
                initial["_label"] = first.Label ?? string.Empty;
            }

            form.Text("_pk", "Dodatno svojstvo – naziv (npr. botanicalName, notes)", string.Empty, "Prazno: bez izmjene svojstava.");
            form.Text("_pv", "Vrijednost svojstva (prazno = briši)", string.Empty, null, v => v.Text("_pk").Trim().Length > 0);
            ctx.Ask(form);

            int changed = 0;
            foreach (ParameterDefinition p in shared)
            {
                FormField f = form.Field(p.Key);
                if (f.Format() == initial[p.Key])
                {
                    continue;
                }

                ParamValue value = f.Kind switch
                {
                    FieldKind.Bool => ParamValue.Of((bool)f.Value),
                    FieldKind.Integer => ParamValue.Of((double)(int)f.Value),
                    FieldKind.Number => ParamValue.Of((double)f.Value),
                    _ => ((string)f.Value).Length == 0 && p.Type == ParameterType.Text ? ParamValue.Null : ParamValue.Of((string)f.Value),
                };
                foreach (ManagedElement m in sel)
                {
                    m.Element!.Parameters[p.Key] = value;
                }

                changed++;
            }

            if (sel.Count == 1 && (string)form.Field("_label").Value != initial["_label"])
            {
                first.Label = (string)form.Field("_label").Value;
                changed++;
            }

            string pk = ((string)form.Field("_pk").Value).Trim();
            if (pk.Length > 0)
            {
                string pv = (string)form.Field("_pv").Value;
                foreach (ManagedElement m in sel)
                {
                    if (pv.Length == 0)
                    {
                        m.Element!.Properties.Remove(pk);
                    }
                    else
                    {
                        m.Element!.Properties[pk] = pv;
                    }
                }

                changed++;
            }

            if (changed == 0)
            {
                ctx.Write("Ništa nije promijenjeno.");
                return;
            }

            int applied = 0;
            foreach (ManagedElement m in sel)
            {
                ValidationReport check = new ProjectValidator(ctx.Catalog, ctx.Settings.Checks).Validate(new[] { Core.Exchange.PackageWriter.ToPackageFrame(m.Element!, ctx.Settings) });
                ValidationIssue? err = check.Issues.FirstOrDefault(i => i.Severity == Severity.Error && i.Code.StartsWith("SDP-P", StringComparison.Ordinal));
                if (err != null)
                {
                    ctx.Write("Nije primijenjeno na " + m.Element!.Label + ": " + err.Message);
                    continue;
                }

                ctx.Svc.Update(m, m.Element!);
                applied++;
            }

            ctx.Write("Izmijenjeno: " + Bs.Elements(applied) + ".");
        }

        internal static ParamValue AskValue(CommandContext ctx, ParameterDefinition def, ParamValue current)
        {
            switch (def.Type)
            {
                case ParameterType.Bool:
                    return ParamValue.Of(ctx.Keyword(def.Label + " [Da/Ne]", new[] { "Yes|Da", "No|Ne" }, current.AsBool() ? "Yes" : "No") == "Yes");
                case ParameterType.Enum:
                    {
                        for (int i = 0; i < def.Options.Count; i++)
                        {
                            ctx.Write("  " + (i + 1).ToString(CultureInfo.InvariantCulture) + " = " + ctx.Catalog.OptionLabel(def.Options[i]));
                        }

                        int cur = Math.Max(0, def.Options.ToList().IndexOf(current.AsText()));
                        int choice = ctx.Integer(def.Label + " (redni broj opcije)", cur + 1, 1);
                        return ParamValue.Of(def.Options[Math.Min(choice, def.Options.Count) - 1]);
                    }
                case ParameterType.Integer:
                    return ParamValue.Of((double)ctx.Integer(def.Label, (int)current.AsNumber(def.Min ?? 1), (int)(def.Min ?? 0)));
                case ParameterType.Length:
                case ParameterType.Number:
                case ParameterType.Angle:
                    return ParamValue.Of(ctx.Number(def.Label + " (" + def.DisplayUnit + ")", current.IsNull ? (def.Min ?? 0) : current.AsNumber(), (def.Min ?? 0) < 0, (def.Min ?? 0) <= 0));
                case ParameterType.Material:
                    {
                        string v = ctx.Text(def.Label + " (ključ materijala, ? za popis)", current.AsText(), false);
                        if (v == "?")
                        {
                            foreach (MaterialDefinition m in ctx.Catalog.Materials)
                            {
                                ctx.Write("  " + m.Key.PadRight(20) + m.Name);
                            }

                            v = ctx.Text(def.Label + " (ključ materijala)", current.AsText(), false);
                        }

                        return ParamValue.Of(v);
                    }

                default:
                    {
                        string v = ctx.Text(def.Label + " (- za brisanje)", current.IsNull ? "-" : current.AsText());
                        return v == "-" ? ParamValue.Null : ParamValue.Of(v);
                    }
            }
        }

        /// <summary>Scriptable parameter change used by the palette: handle(s), key, value.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPSETPARAM", CommandFlags.Modal)]
        public void SetParam() => CommandContext.Run("SDPSETPARAM", ctx =>
        {
            // the palette sends the answers: always the command line
            string handles = ctx.CliText("Handle elemenata (odvojeni zarezom)", null, false);
            string key = ctx.CliText("Parametar", null, false);
            string raw = ctx.CliText("Vrijednost", null, true);
            foreach (string h in handles.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryHandle(ctx, h, out ObjectId id))
                {
                    ctx.Write("Element " + h + " nije pronađen.");
                    continue;
                }

                ManagedElement? m = ctx.Svc.Read((Entity)ctx.Tr.GetObject(id, OpenMode.ForRead));
                ParameterDefinition? def = m?.Type?.Parameter(key);
                if (m?.Element == null || def == null)
                {
                    ctx.Write("Parametar '" + key + "' nije definisan za element " + h + ".");
                    continue;
                }

                ParamValue value = Parse(def, raw);
                SiteElement probe = m.Element;
                ParamValue old = probe.Parameters[key];
                probe.Parameters[key] = value;
                ValidationIssue? err = new ProjectValidator(ctx.Catalog).Validate(new[] { Core.Exchange.PackageWriter.ToPackageFrame(probe, ctx.Settings) })
                    .Issues.FirstOrDefault(i => i.Severity == Severity.Error && i.Code.StartsWith("SDP-P", StringComparison.Ordinal));
                if (err != null)
                {
                    probe.Parameters[key] = old;
                    ctx.Write("Nije primijenjeno: " + err.Message);
                    continue;
                }

                ctx.Svc.Update(m, probe);
            }
        });

        internal static ParamValue Parse(ParameterDefinition def, string raw)
        {
            raw = raw.Trim();
            if (raw.Length == 0 || raw == "-")
            {
                return ParamValue.Null;
            }

            switch (def.Type)
            {
                case ParameterType.Bool:
                    return ParamValue.Of(raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw.Equals("yes", StringComparison.OrdinalIgnoreCase) || raw.Equals("da", StringComparison.OrdinalIgnoreCase) || raw == "1");
                case ParameterType.Length:
                case ParameterType.Number:
                case ParameterType.Integer:
                case ParameterType.Angle:
                    return ParamValue.Of(double.Parse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture));
                default:
                    return ParamValue.Of(raw);
            }
        }

        [CommandMethod("SITEDESIGNPRO", "SDPSELECT", CommandFlags.Modal | CommandFlags.Redraw)]
        public void Select() => CommandContext.Run("SDPSELECT", ctx =>
        {
            string mode = ctx.Keyword("Odabir po [Tipu/Kategoriji/Oznaci/Id/Materijalu/Sve]", new[] { "Type|Tipu", "Category|Kategoriji", "Label|Oznaci", "Id|Id", "Material|Materijalu", "All|Sve" }, "Type");
            Func<ManagedElement, bool> predicate;
            switch (mode)
            {
                case "Type":
                    {
                        ElementType t = ctx.ChooseType("Tip elementa", null);
                        predicate = m => m.Record.TypeId == t.Id;
                        break;
                    }

                case "Category":
                    {
                        string[] cats = ctx.Catalog.Categories.Select(c => c.Id).ToArray();
                        string c = ctx.Keyword("Kategorija [" + string.Join("/", cats) + "]", cats);
                        predicate = m => m.Type?.Category == c;
                        break;
                    }

                case "Label":
                    {
                        string q = ctx.Text("Oznaka ili prefiks (npr. T- ili T-012)", null, false);
                        predicate = m => (m.Record.Label ?? string.Empty).StartsWith(q, StringComparison.OrdinalIgnoreCase);
                        break;
                    }

                case "Id":
                    {
                        string q = ctx.Text("Id elementa (ili njegov početak)", null, false).ToLowerInvariant();
                        predicate = m => m.Record.Id.StartsWith(q, StringComparison.Ordinal);
                        break;
                    }

                case "Material":
                    {
                        string q = ctx.Text("Ključ materijala", null, false);
                        predicate = m => m.Record.Parameters.Any(kv => kv.Value.Kind == ParamKind.Text && kv.Value.AsText() == q && m.Type?.Parameter(kv.Key)?.Type == ParameterType.Material);
                        break;
                    }

                default:
                    predicate = _ => true;
                    break;
            }

            ObjectId[] ids = ctx.Svc.ReadAll().Where(predicate).Select(m => m.ObjectId).ToArray();
            ctx.Ed.SetImpliedSelection(ids);
            ctx.Write("Odabrano: " + Bs.Elements(ids.Length) + ".");
        });

        /// <summary>Handle text (hex) to a live object id; false for text that is not a handle or a missing/erased object.</summary>
        private static bool TryHandle(CommandContext ctx, string text, out ObjectId id)
        {
            id = ObjectId.Null;
            return long.TryParse(text.Trim(), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out long value) &&
                ctx.Db.TryGetObjectId(new Handle(value), out id) && !id.IsErased;
        }

        /// <summary>Zooms to one or more elements by handle (comma separated, used by the validation palette) and selects them.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPZOOM", CommandFlags.Modal | CommandFlags.Redraw)]
        public void Zoom() => CommandContext.Run("SDPZOOM", ctx =>
        {
            string text = ctx.CliText("Handle elementa", null, false);
            var ids = new List<ObjectId>();
            Extents3d? box = null;
            foreach (string h in text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryHandle(ctx, h, out ObjectId id))
                {
                    continue;
                }

                var e = (Entity)ctx.Tr.GetObject(id, OpenMode.ForRead);
                if (e.Bounds is Extents3d b)
                {
                    if (box.HasValue)
                    {
                        Extents3d x = box.Value;
                        x.AddExtents(b);
                        box = x;
                    }
                    else
                    {
                        box = b;
                    }
                }

                ids.Add(id);
            }

            if (ids.Count == 0 || !box.HasValue)
            {
                ctx.Write("Element nije pronađen.");
                return;
            }

            Extents3d ext = box.Value;
            double pad = Math.Max(ext.MaxPoint.DistanceTo(ext.MinPoint), 10 * ctx.K) * 0.6;
            using ViewTableRecord view = ctx.Ed.GetCurrentView();
            Matrix3d wcsToDcs = Matrix3d.WorldToPlane(view.ViewDirection) * Matrix3d.Displacement(view.Target - Point3d.Origin).Inverse();
            Point3d c = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2, (ext.MinPoint.Z + ext.MaxPoint.Z) / 2).TransformBy(wcsToDcs);
            view.CenterPoint = new Point2d(c.X, c.Y);
            view.Height = pad * 2;
            view.Width = pad * 2;
            ctx.Ed.SetCurrentView(view);
            ctx.Ed.SetImpliedSelection(ids.ToArray());
            if (ids.Count > 1)
            {
                ctx.Write("Odabrano: " + Bs.Elements(ids.Count) + ".");
            }
        });

        /// <summary>Repeats a point element along a curve (trees, lights, bollards, benches).</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPPATHARRAY", CommandFlags.Modal)]
        public void PathArray() => CommandContext.RunMajor("SDPPATHARRAY", "Masovno postavljanje (SDPPATHARRAY)", ctx =>
        {
            ObjectId cid = ctx.Entity("Odaberite trasu (polilinija, linija ili luk)", typeof(Curve));
            (Ring ring, bool closed) = ElementService.ReadCurve((Entity)ctx.Tr.GetObject(cid, OpenMode.ForRead));
            ElementType type = ctx.ChooseType("Tip elementa koji se ponavlja", null, GeometryKind.Point);
            var form = new Form("Duž linije – " + type.Name, "duz-linije", "Element " + type.Name + " se ponavlja duž odabrane trase (dužina " + CommandContext.F(GeometryMath.Length(ring, closed) / ctx.K, 2) + " m).");
            form.Number("spacing", "Razmak (m)", 8.0, 0.1, 1000);
            form.Choice("mode", "Način razmaka", new[] { "Fit|Uklopi (jednaki razmaci od početka do kraja)", "Fixed|Fiksni (tačno zadani razmak)" }, "Fit");
            form.Number("start", "Odmak od početka (m)", 0, 0, null, null, null, false, true);
            form.Number("end", "Odmak od kraja (m)", 0, 0, null, null, null, false, true);
            form.Number("lateral", "Bočni odmak lijevo od trase (m, negativno = desno)", 0, null, null, null, null, true, true);
            form.Choice("align", "Rotacija", new[] { "Align|Poravnaj s trasom", "Fixed|Fiksna" }, "Align");
            form.Number("angle", "Dodatna / fiksna rotacija (°)", 0, null, null, "Poravnaj: dodaje se smjeru trase; Fiksna: isti ugao za sve.", null, true, true);
            FormValues fv = ctx.Ask(form);
            double spacing = fv.Number("spacing");
            SpacingMode mode = fv.Choice("mode") == "Fit" ? SpacingMode.Fit : SpacingMode.Fixed;
            double start = fv.Number("start");
            double end = fv.Number("end");
            double lateral = fv.Number("lateral");
            string align = fv.Choice("align");
            double extra = fv.Number("angle") * Math.PI / 180;
            double k = ctx.K;
            List<Placement> placements = PathPlacement.Distribute(ring, closed, spacing * k, start * k, end * k, mode, lateral * k, align == "Align" ? extra : 0);
            List<SiteElement> existing = ctx.ExistingElements();
            foreach (Placement p in placements)
            {
                SiteElement e = ctx.NewElement(type, new PointGeometry(p.Position, align == "Align" ? p.Rotation : extra), existing);
                ctx.Svc.Create(e);
                existing.Add(e);
            }

            ctx.Write("Duž trase postavljeno: " + placements.Count + " × " + type.Name + ".");
        });

        /// <summary>Generates a row of parking bays along an aisle edge.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPPARKING", CommandFlags.Modal)]
        public void Parking() => CommandContext.RunMajor("SDPPARKING", "Masovno postavljanje (SDPPARKING)", ctx =>
        {
            ElementType type = ctx.ChooseType("Tip parking mjesta", "road.parking_bay", GeometryKind.Point);
            if (type.Builder.Id != "parking_bay")
            {
                type = ctx.ChooseType("Tip parking mjesta (generator parking_bay)", null, GeometryKind.Point);
            }

            double angle = ctx.Ask(new Form("Niz parking mjesta", "parking-niz", "Parking mjesta tipa " + type.Name + " popunjavaju ivicu prolaza koju zatim zadate s dvije tačke i stranom. Za mjesta po standardu (okomito, paralelno, 45° s oznakama) koristite karticu Parking mjesta.")
                .Number("angle", "Ugao parking mjesta prema prolazu (°)", 90, 30, 90)).Number("angle");
            Point3d a = ctx.Point("Početak ivice prolaza")!.Value;
            Point3d b = ctx.Point("Kraj ivice prolaza", a)!.Value;
            Point3d side = ctx.Point("Tačka na strani gdje su parking mjesta", b)!.Value;
            double width = type.Parameter("width")!.Default.AsNumber();
            Vector3d dir = b - a;
            bool left = (dir.X * (side.Y - a.Y)) - (dir.Y * (side.X - a.X)) > 0;
            List<Placement> row = ParkingLayout.Row(new Vec3(a.X, a.Y, a.Z), new Vec3(b.X, b.Y, b.Z), width * ctx.K, left, angle);
            List<SiteElement> existing = ctx.ExistingElements();
            int n = 0;
            foreach (Placement p in row)
            {
                SiteElement e = ctx.NewElement(type, new PointGeometry(p.Position, p.Rotation), existing);
                e.Parameters["bayNumber"] = ParamValue.Of((++n).ToString(CultureInfo.InvariantCulture));
                ctx.Svc.Create(e);
                existing.Add(e);
            }

            ctx.Write("Napravljeno parking mjesta: " + row.Count + " (širina " + CommandContext.F(width) + " m, ugao " + CommandContext.F(angle, 1) + "°).");
        });

        /// <summary>Fills a closed boundary with a planting grid of point elements.</summary>
        [CommandMethod("SITEDESIGNPRO", "SDPGRID", CommandFlags.Modal)]
        public void Grid() => CommandContext.RunMajor("SDPGRID", "Masovno postavljanje (SDPGRID)", ctx =>
        {
            ObjectId cid = ctx.Entity("Odaberite zatvorenu granicu", typeof(Curve));
            (Ring ring, bool closed) = ElementService.ReadCurve((Entity)ctx.Tr.GetObject(cid, OpenMode.ForRead));
            if (!closed)
            {
                ctx.Write("Granica mora biti zatvorena.");
                return;
            }

            ElementType type = ctx.ChooseType("Tip elementa", null, GeometryKind.Point);
            var form = new Form("Popuni površinu – " + type.Name, "mreza", "Element " + type.Name + " se raspoređuje u mrežu unutar odabrane granice.");
            form.Number("sx", "Razmak u redu (m)", 1.0, 0.05, 1000);
            form.Number("sy", "Razmak redova (m)", 1.0, 0.05, 1000);
            form.Bool("stagger", "Smaknuti (trouglasti) raspored", true);
            form.Number("margin", "Udaljenost od granice (m)", 0.5, 0, null, null, null, false, true);
            FormValues fv = ctx.Ask(form);
            double sx = fv.Number("sx");
            double sy = fv.Number("sy");
            bool stagger = fv.Bool("stagger");
            double margin = fv.Number("margin");
            double k = ctx.K;
            List<Vec2> outline = GeometryMath.Tessellate(ring, true, 0.05 * k).Select(v => v.XY).ToList();
            List<Vec2> pts = GridLayout.InPolygon(outline, sx * k, sy * k, (ring.Vertices[1].XY - ring.Vertices[0].XY).Angle, margin * k, stagger);
            List<SiteElement> existing = ctx.ExistingElements();
            foreach (Vec2 p in pts)
            {
                SiteElement e = ctx.NewElement(type, new PointGeometry(p.WithZ(ring.Vertices[0].Z), 0), existing);
                ctx.Svc.Create(e);
                existing.Add(e);
            }

            ctx.Write("Postavljeno: " + pts.Count + " × " + type.Name + ".");
        });
    }
}
