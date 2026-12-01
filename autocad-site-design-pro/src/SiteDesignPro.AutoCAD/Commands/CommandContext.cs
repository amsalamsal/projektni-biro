using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using SiteDesignPro.AutoCAD.Data;
using SiteDesignPro.AutoCAD.Infrastructure;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Labels;
using SiteDesignPro.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace SiteDesignPro.AutoCAD.Commands
{
    /// <summary>Thrown to end a command quietly after the user cancels.</summary>
    internal sealed class CommandCancelled : Exception
    {
    }

    /// <summary>
    /// Per-command services: document, editor, one transaction, catalog, project settings and the element service.
    /// All drawing modifications of a command happen in this transaction (one UNDO step); exceptions abort it.
    /// </summary>
    internal sealed class CommandContext : IDisposable
    {
        private bool committed;

        private CommandContext(Document doc)
        {
            Doc = doc;
            Db = doc.Database;
            Ed = doc.Editor;
            Catalog = AcadEnv.Catalog;
            Tr = Db.TransactionManager.StartTransaction();
            Settings = ProjectStore.ReadOrDefault(Db, Tr);
            Svc = new ElementService(Db, Tr, Catalog, Settings);
        }

        public Document Doc { get; }

        public Database Db { get; }

        public Editor Ed { get; }

        public Transaction Tr { get; }

        public ElementCatalog Catalog { get; }

        public ProjectSettings Settings { get; }

        public ElementService Svc { get; }

        public double K => Settings.Scale.DrawingUnitsPerMeter;

        /// <summary>Commands that draw or change elements: a new error in the project is shown right after them.</summary>
        private static readonly HashSet<string> Watched = new HashSet<string>(StringComparer.Ordinal)
        {
            "SDPPLACE", "SDPZNAK", "SDPZNAKPROMIJENI", "SDPDRAW", "SDPEDIT", "SDPCONVERT", "SDPPATHARRAY", "SDPGRID", "SDPPARKING", "SDPPARKINGOKOMITO", "SDPPARKINGPARALELNO",
            "SDPPARKINGUGAO", "SDPULICA", "SDPULICAUREDI", "SDPKRUZNITOK", "SDPPJESACKIPRIJELAZ", "SDPGARAZNARAMPA", "SDPRAMPAINVALIDI", "SDPKOTACESTE",
        };

        /// <summary>
        /// Commands whose result is a report (terrain, heights, tables, indicators, checks): what they write in the
        /// command line is also shown in one window at the end, so nothing has to be read from the command line.
        /// </summary>
        private static readonly Dictionary<string, string> Reported = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SDPTEREN"] = "Teren", ["SDPANALIZATERENA"] = "Analiza terena", ["SDPPROFIL"] = "Profil terena",
            ["SDPKOTEIZOZNAKA"] = "Kote iz oznaka", ["SDPPOKAZATELJI"] = "Urbanistički pokazatelji",
            ["SDPPROHODNOST"] = "Prohodnost vozila", ["SDPSCHEDULE"] = "Tabele", ["SDPSCHEDULECSV"] = "Tabele za Excel", ["SDPQUANTITIES"] = "Količine",
            ["SDPAUDIT"] = "Provjera podataka", ["SDPPROVJERADWG"] = "Provjera crteža", ["SDPMAPIRANJE"] = "Mapiranje slojeva", ["SDPPREUZMI"] = "Postojeći DWG",
            ["SDPKML"] = "KML", ["SDPLAYERS"] = "Slojevi", ["SDPCLEARANCE"] = "Zone sigurnosti", ["SDPLIGHTCOVER"] = "Pokrivenost rasvjetom",
            ["SDPPREZENTACIJA"] = "Prezentacija", ["SDPGARAZNARAMPA"] = "Garažna rampa", ["SDPRAMPAPRESJEK"] = "Presjek rampe", ["SDPVISINECESTA"] = "Visine ceste",
            ["SDPCESTEOSVJEZI"] = "Osvježavanje saobraćajnica",
        };

        /// <summary>Lines written by the running command, for <see cref="Reported"/> commands.</summary>
        private List<string>? transcript;

        /// <summary>The errors of each drawing as last seen (code and element), to tell the new ones.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Database, HashSet<string>> KnownErrors = new System.Runtime.CompilerServices.ConditionalWeakTable<Database, HashSet<string>>();

        private const int WatchLimit = 1500;

        private static Dictionary<string, string> Errors(CommandContext ctx)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            List<SiteElement> elements = ctx.Svc.ReadAll().Where(m => m.Element != null && !m.IsCopy).Select(m => Core.Exchange.PackageWriter.ToPackageFrame(m.Element!, ctx.Settings)).ToList();
            if (elements.Count > WatchLimit)
            {
                return map;
            }

            Dictionary<string, string> labels = elements.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First().Label ?? g.First().Name, StringComparer.Ordinal);
            foreach (Core.Validation.ValidationIssue i in new Core.Validation.ProjectValidator(ctx.Catalog, ctx.Settings.Checks).Validate(elements).Issues)
            {
                if (i.Severity != Core.Validation.Severity.Error)
                {
                    continue;
                }

                string key = i.Code + "|" + i.ElementId;
                string who = i.ElementId != null && labels.TryGetValue(i.ElementId, out string? l) ? l + ": " : string.Empty;
                map[key] = who + i.Message;
            }

            return map;
        }

        private static void Baseline(CommandContext ctx)
        {
            if (!KnownErrors.TryGetValue(ctx.Db, out _))
            {
                KnownErrors.Add(ctx.Db, new HashSet<string>(Errors(ctx).Keys, StringComparer.Ordinal));
            }
        }

        private static List<string> NewErrors(CommandContext ctx)
        {
            try
            {
                Dictionary<string, string> now = Errors(ctx);
                HashSet<string> known = KnownErrors.GetValue(ctx.Db, _ => new HashSet<string>(StringComparer.Ordinal));
                List<string> fresh = now.Where(kv => !known.Contains(kv.Key)).Select(kv => kv.Value).ToList();
                known.Clear();
                known.UnionWith(now.Keys);
                return fresh;
            }
            catch (System.Exception ex) when (!(ex is CommandCancelled))
            {
                Log.Warn("Provjera poslije naredbe nije uspjela: " + ex.Message);
                return new List<string>();
            }
        }

        /// <summary>Runs a command body with error handling, logging and transaction management.</summary>
        public static void Run(string name, Action<CommandContext> body) => Run(name, null, body);

        /// <summary>
        /// Runs a major operation (bulk placement, import, terrain, synchronisation): the saved drawing is backed up
        /// first, the operation is journalled, and everything happens in one transaction (one UNDO step); on any
        /// error the transaction is aborted so no half-created geometry remains.
        /// </summary>
        public static void RunMajor(string name, string operation, Action<CommandContext> body) => Run(name, operation, body);

        private static void Run(string name, string? majorOperation, Action<CommandContext> body)
        {
            Document? doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return;
            }

            string journalId = string.Empty;
            try
            {
                using var ctx = new CommandContext(doc);
                if (majorOperation != null)
                {
                    string? backup = SafetyHost.BackupDrawing(doc.Database, ctx.Settings.Backups, majorOperation, out string note);
                    if (note.Length > 0)
                    {
                        ctx.Write(note);
                    }

                    journalId = SafetyHost.Begin(majorOperation, doc.Database, backup);
                }

                bool report = Reported.TryGetValue(name, out string? reportTitle) && UseDialogs;
                if (report)
                {
                    ctx.transcript = new List<string>();
                }

                bool watch = Watched.Contains(name) && UseDialogs;
                if (watch)
                {
                    Baseline(ctx);
                }

                body(ctx);
                List<string> fresh = watch ? NewErrors(ctx) : new List<string>();
                ctx.Commit();
                SafetyHost.End(journalId, Core.Safety.JournalState.Completed);
                if (report && ctx.transcript!.Count > 0)
                {
                    ShowTranscript(reportTitle!, ctx.transcript);
                }

                if (fresh.Count > 0)
                {
                    UI.InfoDialog.Present("Provjera", fresh.Count == 1 ? "Ova izmjena je napravila grešku u projektu" : "Ova izmjena je napravila " + fresh.Count + " greške u projektu",
                        Array.Empty<(string, string)>(), new[] { "Ispravite odmah ili poništite izmjenu (U). Sve greške: Provjera → Provjeri projekat." }, fresh.Take(6));
                }
            }
            catch (CommandCancelled)
            {
                SafetyHost.End(journalId, Core.Safety.JournalState.RolledBack, "Prekinuo korisnik.");
                doc.Editor.WriteMessage("\n*Prekinuto*");
            }
            catch (Core.Validation.DesignRuleException ex)
            {
                // a technical minimum: nothing is drawn, and the user is told why (not an error of the program)
                SafetyHost.End(journalId, Core.Safety.JournalState.RolledBack, ex.Message);
                doc.Editor.WriteMessage("\n" + ex.Message + "\nIzmjene su poništene.");
                if (UseDialogs)
                {
                    UI.InfoDialog.Present("Tehnički minimum", "Ovo se ne može projektovati", Array.Empty<(string, string)>(), new[] { "Ništa nije nacrtano ni izmijenjeno. Promijenite podatke i pokušajte ponovo." }, new[] { ex.Message });
                }
                else
                {
                    Autodesk.AutoCAD.ApplicationServices.Core.Application.ShowAlertDialog(ex.Message + "\n\nIzmjene su poništene.");
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                SafetyHost.End(journalId, Core.Safety.JournalState.RolledBack, ex.Message);
                Log.Error(name + " nije uspjela (AutoCAD " + ex.ErrorStatus + "); izmjene su poništene", ex);
            }
            catch (Exception ex)
            {
                // Every other error is reported too: an exception escaping a command shows AutoCAD's crash dialog.
                SafetyHost.End(journalId, Core.Safety.JournalState.RolledBack, ex.Message);
                Log.Error(name + " nije uspjela; izmjene su poništene", ex);
            }
        }

        /// <summary>Runs a command body that needs no transaction (opening files, palettes) with the same error reporting.</summary>
        public static void Safe(string name, Action body)
        {
            try
            {
                body();
            }
            catch (CommandCancelled)
            {
                AcadEnv.Message("*Prekinuto*");
            }
            catch (Exception ex)
            {
                Log.Error(name + " nije uspjela", ex);
            }
        }

        public void Commit()
        {
            if (!committed)
            {
                Tr.Commit();
                committed = true;
            }
        }

        public void SaveSettings()
        {
            ProjectStore.Write(Db, Tr, Settings);
        }

        public void Dispose()
        {
            Tr.Dispose();
        }

        /// <summary>Whether the drawing has been saved under a name (an unsaved one still carries the template path).</summary>
        public bool Titled
        {
            get
            {
                try
                {
                    return Convert.ToInt32(AcApp.GetSystemVariable("DWGTITLED"), CultureInfo.InvariantCulture) != 0 && !Db.Filename.EndsWith(".dwt", StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception)
                {
                    return !string.IsNullOrEmpty(Db.Filename) && !Db.Filename.EndsWith(".dwt", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        /// <summary>The name of the project as shown to the user: the project name, else the drawing name (Drawing1).</summary>
        public string ProjectTitle
        {
            get
            {
                string template = System.IO.Path.GetFileNameWithoutExtension(Db.Filename ?? string.Empty);
                string name = Settings.Name ?? string.Empty;
                if (name.Length > 0 && (Titled || !string.Equals(name, template, StringComparison.OrdinalIgnoreCase)))
                {
                    return name;
                }

                return System.IO.Path.GetFileNameWithoutExtension(Doc.Name ?? string.Empty) is string d && d.Length > 0 ? d : "Projekat";
            }
        }

        public void Write(string text)
        {
            Ed.WriteMessage("\n" + text);
            transcript?.Add(text);
        }

        /// <summary>
        /// The lines of a report command in a window: "Naziv: vrijednost" lines become rows, warnings ("!" or
        /// "Upozorenje") go to the warnings, the rest are notes.
        /// </summary>
        private static void ShowTranscript(string title, List<string> lines)
        {
            var rows = new List<(string, string)>();
            var notes = new List<string>();
            var warnings = new List<string>();
            foreach (string raw in lines.SelectMany(l => l.Split('\n')))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (line.StartsWith("!", StringComparison.Ordinal) || line.StartsWith("Upozorenje", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Greška", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(line.TrimStart('!', ' '));
                    continue;
                }

                // a table line: "Ivičnjak      74,93 m" (columns aligned with spaces) or "Naziv: vrijednost"
                System.Text.RegularExpressions.Match column = System.Text.RegularExpressions.Regex.Match(line, @"^(\S.{1,60}?)\s{2,}(\S.{0,80})$");
                int colon = line.IndexOf(": ", StringComparison.Ordinal);
                if (column.Success && rows.Count < 60)
                {
                    rows.Add((column.Groups[1].Value.Trim(), System.Text.RegularExpressions.Regex.Replace(column.Groups[2].Value.Trim(), @"\s{2,}", "  ")));
                }
                else if (colon > 0 && colon <= 40 && line.Length - colon <= 90 && rows.Count < 60)
                {
                    rows.Add((line.Substring(0, colon), line.Substring(colon + 2)));
                }
                else
                {
                    notes.Add(line);
                }
            }

            string heading = notes.Count > 0 && rows.Count == 0 && notes.Count <= 2 ? notes[0] : title;
            if (heading != title)
            {
                notes.RemoveAt(0);
            }

            UI.InfoDialog.Present(title, heading, rows, notes.Take(30), warnings.Take(15));
        }

        // ------------------------------------------------------------------ prompts

        /// <summary>
        /// Keyword prompt. A keyword may be given as "Global|Lokalni": the Bosnian local name is shown and typed,
        /// the global name is returned (so code can compare stable names). Without '|' both names are the same.
        /// </summary>
        /// <summary>The title of a one-question window: the question itself when short, else "Pitanje" (the question is in the window).</summary>
        private static string ShortTitle(string label)
        {
            string first = label.Split(new[] { ". ", "? ", "\n" }, StringSplitOptions.None)[0].Trim().TrimEnd('.', '?', ':');
            return first.Length <= 48 ? first : "Pitanje";
        }

        public string Keyword(string message, string[] keywords, string? defaultKeyword = null)
        {
            if (UseDialogs)
            {
                string label = Strip(message);
                var f = new Form(ShortTitle(label)).Choice("v", label, keywords, defaultKeyword ?? FormField.Global(keywords[0]));
                return Ask(f).Choice("v");
            }

            return CliKeyword(message, keywords, defaultKeyword);
        }

        private string CliKeyword(string message, string[] keywords, string? defaultKeyword)
        {
            var o = new PromptKeywordOptions("\n" + message);
            foreach (string k in keywords)
            {
                int bar = k.IndexOf('|');
                if (bar > 0)
                {
                    o.Keywords.Add(k.Substring(0, bar), k.Substring(bar + 1), k.Substring(bar + 1));
                }
                else
                {
                    o.Keywords.Add(k);
                }
            }

            if (defaultKeyword != null)
            {
                o.Keywords.Default = defaultKeyword;
            }

            // The messages already list the keywords in [...]; AutoCAD must not append them a second time.
            if (message.Contains("["))
            {
                o.AppendKeywordsToMessage = false;
                if (defaultKeyword != null)
                {
                    string shown = keywords.Select(k => k.Split('|')).Where(p => p[0] == defaultKeyword).Select(p => p[p.Length - 1]).FirstOrDefault() ?? defaultKeyword;
                    o.Message = "\n" + message + " <" + shown + ">";
                }
            }

            o.AllowNone = defaultKeyword != null;
            PromptResult r = Ed.GetKeywords(o);
            if (r.Status == PromptStatus.None && defaultKeyword != null)
            {
                return defaultKeyword;
            }

            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.StringResult;
        }

        public string Text(string message, string? defaultValue = null, bool allowSpaces = true)
        {
            if (UseDialogs)
            {
                var f = new Form(Strip(message)).Text("v", Strip(message), defaultValue ?? string.Empty, null, null, defaultValue != null);
                return Ask(f).Text("v");
            }

            return CliText(message, defaultValue, allowSpaces);
        }

        /// <summary>Always in the command line: for commands that the palette feeds with their answers (SDPSETPARAM, SDPZOOM).</summary>
        internal string CliText(string message, string? defaultValue, bool allowSpaces)
        {
            var o = new PromptStringOptions("\n" + message + (defaultValue != null ? " <" + defaultValue + ">" : string.Empty) + ": ") { AllowSpaces = allowSpaces };
            PromptResult r = Ed.GetString(o);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.StringResult.Length == 0 && defaultValue != null ? defaultValue : r.StringResult;
        }

        /// <summary>
        /// Number prompt that accepts both the decimal comma (Bosnian) and the decimal point. The default is shown
        /// with a comma and Enter accepts it.
        /// </summary>
        public double Number(string message, double defaultValue, bool allowNegative = false, bool allowZero = false)
        {
            if (UseDialogs)
            {
                var f = new Form(Strip(message)).Number("v", Strip(message), defaultValue, null, null, null, null, allowNegative, allowZero);
                return Ask(f).Number("v");
            }

            return CliNumber(message, defaultValue, allowNegative, allowZero);
        }

        private double CliNumber(string message, double defaultValue, bool allowNegative, bool allowZero)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var o = new PromptStringOptions("\n" + message + " <" + F(defaultValue, 4) + ">: ") { AllowSpaces = false };
                PromptResult r = Ed.GetString(o);
                if (r.Status != PromptStatus.OK)
                {
                    throw new CommandCancelled();
                }

                string text = r.StringResult.Trim();
                if (text.Length == 0)
                {
                    return defaultValue;
                }

                if (!Core.Text.Bs.TryParse(text, out double v))
                {
                    Write("Upišite broj, npr. 2,5 ili 2.5.");
                    continue;
                }

                if (v < 0 && !allowNegative)
                {
                    Write("Vrijednost ne može biti negativna.");
                    continue;
                }

                if (v == 0 && !allowZero)
                {
                    Write("Vrijednost mora biti veća od nule.");
                    continue;
                }

                return v;
            }

            throw new CommandCancelled();
        }

        public int Integer(string message, int defaultValue, int min = 1)
        {
            if (UseDialogs)
            {
                var f = new Form(Strip(message)).Integer("v", Strip(message), defaultValue, min);
                return Ask(f).Integer("v");
            }

            return CliInteger(message, defaultValue, min);
        }

        private int CliInteger(string message, int defaultValue, int min)
        {
            var o = new PromptIntegerOptions("\n" + message) { DefaultValue = defaultValue, UseDefaultValue = true, LowerLimit = min, AllowNegative = min < 0, AllowZero = min <= 0 };
            PromptIntegerResult r = Ed.GetInteger(o);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.Value;
        }

        public Point3d? Point(string message, Point3d? basePoint = null, bool allowNone = false)
        {
            var o = new PromptPointOptions("\n" + message) { AllowNone = allowNone };
            if (basePoint.HasValue)
            {
                o.BasePoint = basePoint.Value.TransformBy(Ed.CurrentUserCoordinateSystem.Inverse());
                o.UseBasePoint = true;
            }

            PromptPointResult r = Ed.GetPoint(o);
            if (r.Status == PromptStatus.None && allowNone)
            {
                return null;
            }

            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.Value.TransformBy(Ed.CurrentUserCoordinateSystem);
        }

        /// <summary>A point picked with a live preview of what it will make, drawn at the cursor.</summary>
        public Point3d? PointPreview(string message, Point3d? basePoint, bool allowNone, Func<Point3d, List<Commands.PreviewShape>> preview)
        {
            var jig = new Commands.PreviewJig(message, basePoint, allowNone, preview);
            PromptResult r = Ed.Drag(jig);
            if (r.Status == PromptStatus.None && allowNone)
            {
                return null;
            }

            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return jig.Current;
        }

        public double Angle(string message, Point3d basePoint, double defaultRadians)
        {
            var o = new PromptAngleOptions("\n" + message) { BasePoint = basePoint.TransformBy(Ed.CurrentUserCoordinateSystem.Inverse()), UseBasePoint = true, DefaultValue = defaultRadians, UseDefaultValue = true, AllowNone = true };
            PromptDoubleResult r = Ed.GetAngle(o);
            if (r.Status == PromptStatus.None)
            {
                return defaultRadians;
            }

            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            // GetAngle returns the angle in the current UCS; convert to WCS about the UCS Z axis
            Matrix3d ucs = Ed.CurrentUserCoordinateSystem;
            Vector3d x = Vector3d.XAxis.TransformBy(ucs);
            return GeometryMath.NormalizeAngle(r.Value + Math.Atan2(x.Y, x.X));
        }

        public ObjectId Entity(string message, params Type[] allowed)
        {
            var o = new PromptEntityOptions("\n" + message);
            if (allowed.Length > 0)
            {
                o.SetRejectMessage("\nOva vrsta objekta nije podržana.");
                foreach (Type t in allowed)
                {
                    o.AddAllowedClass(t, false);
                }
            }

            PromptEntityResult r = Ed.GetEntity(o);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.ObjectId;
        }

        /// <summary>Selects managed elements (implied selection first); "All" selects every managed element.</summary>
        public List<ManagedElement> SelectElements(string message, bool allowAll = true, Func<ManagedElement, bool>? filter = null)
        {
            var sf = new SelectionFilter(new[] { new TypedValue((int)DxfCode.ExtendedDataRegAppName, ElementStore.App) });
            PromptSelectionResult implied = Ed.SelectImplied();
            ObjectId[] ids;
            if (implied.Status == PromptStatus.OK && implied.Value.Count > 0)
            {
                ids = implied.Value.GetObjectIds();
                Ed.SetImpliedSelection(Array.Empty<ObjectId>());
            }
            else
            {
                var o = new PromptSelectionOptions { MessageForAdding = "\n" + message + (allowAll ? " (ili Enter za sve)" : string.Empty) };
                PromptSelectionResult r = Ed.GetSelection(o, sf);
                if (r.Status == PromptStatus.Error && allowAll)
                {
                    PromptSelectionResult all = Ed.SelectAll(sf);
                    ids = all.Status == PromptStatus.OK ? all.Value.GetObjectIds() : Array.Empty<ObjectId>();
                }
                else if (r.Status != PromptStatus.OK)
                {
                    throw new CommandCancelled();
                }
                else
                {
                    ids = r.Value.GetObjectIds();
                }
            }

            var result = new List<ManagedElement>();
            foreach (ObjectId id in ids)
            {
                if (Tr.GetObject(id, OpenMode.ForRead) is Entity e && ElementStore.IsManaged(e))
                {
                    ManagedElement? m = Svc.Read(e);
                    if (m != null && (filter == null || filter(m)))
                    {
                        result.Add(m);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Element type preselected by the ribbon or the palette for the next command (instead of typing its id into
        /// the command line). Consumed by the first <see cref="ChooseType"/> call that accepts its geometry.
        /// </summary>
        public static string? TypeHint
        {
            get => typeHint != null && (DateTime.UtcNow - typeHintSet).TotalSeconds < 15 ? typeHint : null;
            set
            {
                typeHint = value;
                typeHintSet = DateTime.UtcNow;
            }
        }

        private static string? typeHint;
        private static DateTime typeHintSet;

        /// <summary>
        /// True when a person runs the command (windows open); false inside scripts and AutoLISP calls, where every
        /// answer comes from the command line. FILEDIA does not matter (it is about file dialogs only, and a script
        /// may leave it at 0).
        /// </summary>
        public static bool Interactive
        {
            get
            {
                try
                {
                    int active = Convert.ToInt32(AcApp.GetSystemVariable("CMDACTIVE"), CultureInfo.InvariantCulture);
                    return (active & (4 | 32)) == 0;
                }
                catch (System.Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Questions are asked in windows (a person at the keyboard, and the preference "unos u prozorima" on – the
        /// default); otherwise in the command line.
        /// </summary>
        public static bool UseDialogs => Interactive && UI.Preferences.Current.Default("dialogs", "1") != "0";

        /// <summary>
        /// Asks all questions of a form: in one window for a person, one after the other in the command line for a
        /// script (fields whose condition is not met are skipped). Cancel stops the command.
        /// </summary>
        public FormValues Ask(Form form)
        {
            form.Recall();
            if (UseDialogs)
            {
                if (!UI.FormDialog.Ask(form))
                {
                    throw new CommandCancelled();
                }
            }
            else
            {
                foreach (FormField f in form.Fields.Where(x => x.Kind != FieldKind.Header))
                {
                    if (f.When != null && !f.When(form.Values()))
                    {
                        continue;
                    }

                    string label = f.Label.TrimEnd(':');
                    switch (f.Kind)
                    {
                        case FieldKind.Number:
                            for (int attempt = 0; ; attempt++)
                            {
                                double v = CliNumber(label, (double)f.Value, !f.Min.HasValue || f.Min.Value < 0, f.AllowZero);
                                if (f.TryParse(F(v, 6), out object? ok, out string err))
                                {
                                    f.Value = ok!;
                                    break;
                                }

                                Write(err);
                                if (attempt > 5)
                                {
                                    throw new CommandCancelled();
                                }
                            }

                            break;
                        case FieldKind.Integer:
                            f.Value = Math.Min(CliInteger(label, (int)f.Value, (int)(f.Min ?? 0)), (int)(f.Max ?? int.MaxValue));
                            break;
                        case FieldKind.Bool:
                            f.Value = CliKeyword(label + " [Da/Ne]", new[] { "Yes|Da", "No|Ne" }, (bool)f.Value ? "Yes" : "No") == "Yes";
                            break;
                        case FieldKind.Choice:
                            f.Value = CliKeyword(label + " [" + string.Join("/", f.Options.Select(FormField.Shown)) + "]", f.Options, (string)f.Value);
                            break;
                        default:
                            f.Value = CliText(label, f.Format().Length > 0 || f.AllowEmpty ? f.Format() : null, true);
                            break;
                    }
                }

                string? check = form.Check?.Invoke(form.Values());
                if (check != null)
                {
                    Write(check);
                    throw new CommandCancelled();
                }
            }

            form.Remember();
            return form.Values();
        }

        /// <summary>
        /// A file to open: the Windows file window for a person (whatever FILEDIA is), the command line for a script.
        /// The last folder is remembered per filter. Cancel stops the command.
        /// </summary>
        public string FileForOpen(PromptOpenFileOptions o)
        {
            if (UseDialogs)
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = o.DialogCaption, Filter = o.Filter, CheckFileExists = true, InitialDirectory = LastFolder(o.Filter, o.InitialDirectory) };
                if (d.ShowDialog() != true)
                {
                    throw new CommandCancelled();
                }

                RememberFolder(o.Filter, d.FileName);
                return d.FileName;
            }

            PromptFileNameResult r = Ed.GetFileNameForOpen(o);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.StringResult;
        }

        /// <summary>A file to save: the Windows file window for a person, the command line for a script.</summary>
        public string FileForSave(PromptSaveFileOptions o)
        {
            if (UseDialogs)
            {
                string initial = o.InitialFileName ?? string.Empty;
                var d = new Microsoft.Win32.SaveFileDialog
                {
                    Title = o.DialogCaption,
                    Filter = o.Filter,
                    OverwritePrompt = true,
                    FileName = System.IO.Path.GetFileName(initial),
                    InitialDirectory = System.IO.Path.IsPathRooted(initial) && System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(initial)) ? System.IO.Path.GetDirectoryName(initial) : LastFolder(o.Filter, o.InitialDirectory),
                };
                if (d.ShowDialog() != true)
                {
                    throw new CommandCancelled();
                }

                RememberFolder(o.Filter, d.FileName);
                return d.FileName;
            }

            PromptFileNameResult r = Ed.GetFileNameForSave(o);
            if (r.Status != PromptStatus.OK)
            {
                throw new CommandCancelled();
            }

            return r.StringResult;
        }

        private static string LastFolder(string? filter, string? fallback)
        {
            string last = UI.Preferences.Current.Default("folder:" + (filter ?? string.Empty), string.Empty);
            if (last.Length > 0 && System.IO.Directory.Exists(last))
            {
                return last;
            }

            return !string.IsNullOrEmpty(fallback) && System.IO.Directory.Exists(fallback) ? fallback! : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        private static void RememberFolder(string? filter, string file)
        {
            string? dir = System.IO.Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir))
            {
                UI.Preferences.Current.RememberDefault("folder:" + (filter ?? string.Empty), dir!);
            }
        }

        /// <summary>A command-line prompt as the label of a window field: without the keyword list in [...].</summary>
        private static string Strip(string message)
        {
            int i = message.IndexOf('[');
            int j = i < 0 ? -1 : message.IndexOf(']', i);
            string s = i >= 0 && j > i ? (message.Substring(0, i) + message.Substring(j + 1)).Trim() : message.Trim();
            return s.TrimEnd(':', ' ', '?').Length > 0 ? s.TrimEnd(':', ' ') : message;
        }

        /// <summary>
        /// Asks for an element type: a type preselected by the ribbon or palette, otherwise a searchable list window
        /// for a person, or an id / name fragment typed in the command line in scripts.
        /// </summary>
        public ElementType ChooseType(string message, string? argument, params GeometryKind[] kinds)
        {
            if (argument == null && TypeHint != null)
            {
                ElementType? hinted = Catalog.FindType(TypeHint);
                TypeHint = null;
                if (hinted != null && (kinds.Length == 0 || kinds.Contains(hinted.Geometry)))
                {
                    return hinted;
                }
            }

            if (argument == null && UseDialogs)
            {
                ElementType? picked = UI.TypePickerDialog.Pick(message, kinds);
                if (picked == null)
                {
                    throw new CommandCancelled();
                }

                Write(message + ": " + picked.Name);
                return picked;
            }

            string query = argument ?? Text(message + " (id tipa ili dio naziva, ? za popis)", null, true);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                IEnumerable<ElementType> pool = Catalog.PlaceableTypes.Where(t => kinds.Length == 0 || kinds.Contains(t.Geometry));
                ElementType? exact = pool.FirstOrDefault(t => string.Equals(t.Id, query, StringComparison.OrdinalIgnoreCase));
                if (exact != null)
                {
                    return exact;
                }

                List<ElementType> matches = query == "?" ? pool.ToList() : pool.Where(t => t.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || t.NameEn.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || t.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (matches.Count == 1)
                {
                    return matches[0];
                }

                if (matches.Count == 0)
                {
                    Write("Nijedan tip elementa ne odgovara upitu '" + query + "'.");
                }
                else
                {
                    foreach (ElementType t in matches.Take(40))
                    {
                        Write("  " + t.Id.PadRight(40) + t.Name);
                    }

                    if (matches.Count > 40)
                    {
                        Write("  ... još " + (matches.Count - 40) + "; suzite pretragu ili koristite paletu Vanjsko uređenje PRO.");
                    }
                }

                query = Text(message + " (id tipa)", null, true);
            }

            throw new CommandCancelled();
        }

        /// <summary>New element with type defaults, next label and the given drawing-frame geometry.</summary>
        public SiteElement NewElement(ElementType type, ElementGeometry geometry, IEnumerable<SiteElement> existing)
        {
            var e = new SiteElement(SiteElement.NewId(), type.Id, geometry) { Name = type.Name, Parameters = type.CreateDefaultParameters() };
            e.Label = new LabelNumbering(Settings.Labels, Catalog).Next(type, existing);
            return e;
        }

        /// <summary>All elements currently in the drawing (drawing frame), for numbering.</summary>
        public List<SiteElement> ExistingElements() => Svc.ReadAll().Where(m => m.Element != null && !m.IsCopy).Select(m => m.Element!).ToList();

        /// <summary>Display number with a decimal comma (Bosnian), trailing zeros removed.</summary>
        public static string F(double v, int decimals = 3) => v.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture).Replace('.', ',');
    }
}
