using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SiteDesignPro.AutoCAD.Infrastructure;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace SiteDesignPro.AutoCAD.UI
{
    /// <summary>
    /// Picture list of the traffic signs (the same signs as the SketchUp models), with search and groups, so the
    /// person sees exactly which sign is placed.
    /// </summary>
    internal sealed class TrafficSignPicker : Window
    {
        private static readonly Dictionary<string, ImageSource> Images = new Dictionary<string, ImageSource>(StringComparer.Ordinal);
        private static string lastGroup = string.Empty;

        private readonly TextBox search = new TextBox { Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), MinWidth = 220 };
        private readonly ComboBox group = new ComboBox { MinWidth = 200 };
        private readonly ListBox list = new ListBox { BorderThickness = new Thickness(0) };
        private readonly TextBlock chosen = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly string? current;

        private TrafficSignPicker(string? current)
        {
            this.current = current;
            Title = "Saobraćajni znak";
            Width = 860;
            Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            var root = new DockPanel { Margin = new Thickness(10) };
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            top.Children.Add(new TextBlock { Text = "Pretraga:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            top.Children.Add(search);
            group.Items.Add(new ComboBoxItem { Content = "Svi znakovi (" + TrafficSigns.All.Count + ")", Tag = string.Empty });
            foreach ((string id, string name) in TrafficSigns.Groups)
            {
                group.Items.Add(new ComboBoxItem { Content = name + " (" + TrafficSigns.All.Count(s => s.Group == id) + ")", Tag = id });
            }

            group.SelectedItem = group.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (TrafficSigns.Find(current)?.Group ?? lastGroup)) ?? group.Items[0];
            DockPanel.SetDock(group, Dock.Right);
            top.Children.Insert(0, group);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var ok = new Button { Content = "Odaberi", IsDefault = true, MinWidth = 90, Margin = new Thickness(8, 0, 6, 0), Padding = new Thickness(8, 3, 8, 3) };
            var cancel = new Button { Content = "Odustani", IsCancel = true, MinWidth = 90, Padding = new Thickness(8, 3, 8, 3) };
            ok.Click += (s, e) => Accept();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(chosen);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            var panel = new FrameworkElementFactory(typeof(WrapPanel));
            list.ItemsPanel = new ItemsPanelTemplate(panel);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            root.Children.Add(list);
            Content = root;

            search.TextChanged += (s, e) => Log.Guard("Pretraga znakova", Fill);
            group.SelectionChanged += (s, e) => Log.Guard("Pretraga znakova", Fill);
            list.SelectionChanged += (s, e) => chosen.Text = (list.SelectedItem as ListBoxItem)?.Tag is string id ? TrafficSigns.Find(id)?.Name ?? string.Empty : string.Empty;
            list.MouseDoubleClick += (s, e) => Accept();
            Loaded += (s, e) =>
            {
                search.Focus();
                Keyboard.Focus(search);
            };
            Fill();
        }

        public string? Result { get; private set; }

        /// <summary>Shows the signs modally over AutoCAD; the chosen sign's id, or null when the person cancels.</summary>
        public static string? Pick(string? current = null)
        {
            if (TrafficSigns.All.Count == 0)
            {
                return null;
            }

            var dlg = new TrafficSignPicker(current);
            bool? ok = AcApp.ShowModalWindow(dlg);
            if (ok == true && dlg.Result != null)
            {
                lastGroup = TrafficSigns.Find(dlg.Result)?.Group ?? string.Empty;
                return dlg.Result;
            }

            return null;
        }

        /// <summary>The sign's front view as a vector picture (cached).</summary>
        public static ImageSource Image(TrafficSign sign)
        {
            if (Images.TryGetValue(sign.Id, out ImageSource? img))
            {
                return img;
            }

            var group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                // a transparent frame keeps every picture at the same scale as its larger side
                double size = Math.Max(sign.Width, sign.PlateHeight);
                double cx = (sign.Left + sign.Right) / 2, cy = (sign.Bottom + sign.Top) / 2;
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(cx - (size / 2), -cy - (size / 2), size, size));
                foreach (TrafficSignLayer layer in sign.Layers)
                {
                    var brush = new SolidColorBrush(Color.FromRgb(layer.R, layer.G, layer.B));
                    brush.Freeze();
                    dc.DrawGeometry(brush, null, Geometry(layer.Faces.SelectMany(f => f.Loops).ToList(), v => new Point(v.X, -v.Y)));
                }
            }

            var image = new DrawingImage(group);
            image.Freeze();
            Images[sign.Id] = image;
            return image;
        }

        /// <summary>Loops as one filled geometry; nested loops alternate (even-odd), like the hatch in the drawing.</summary>
        public static StreamGeometry Geometry(IReadOnlyList<IReadOnlyList<Vec2>> loops, Func<Vec2, Point> map)
        {
            var geo = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (StreamGeometryContext g = geo.Open())
            {
                foreach (IReadOnlyList<Vec2> loop in loops)
                {
                    if (loop.Count < 3)
                    {
                        continue;
                    }

                    g.BeginFigure(map(loop[0]), true, true);
                    g.PolyLineTo(loop.Skip(1).Select(map).ToList(), false, false);
                }
            }

            geo.Freeze();
            return geo;
        }

        private void Accept()
        {
            if (list.SelectedItem is ListBoxItem item && item.Tag is string id)
            {
                Result = id;
                DialogResult = true;
            }
            else if (list.Items.Count == 1 && list.Items[0] is ListBoxItem only && only.Tag is string onlyId)
            {
                Result = onlyId;
                DialogResult = true;
            }
        }

        private void Fill()
        {
            string q = search.Text.Trim();
            string g = (group.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
            IEnumerable<TrafficSign> signs = TrafficSigns.All;
            if (q.Length > 0)
            {
                // a search looks through all groups
                signs = signs.Where(s => Fold(s.Name + " " + TrafficSigns.GroupName(s.Group)).Contains(Fold(q)));
            }
            else if (g.Length > 0)
            {
                signs = signs.Where(s => s.Group == g);
            }

            list.Items.Clear();
            ListBoxItem? selected = null;
            foreach (TrafficSign s in signs)
            {
                var tile = new StackPanel { Width = 118, Margin = new Thickness(3) };
                tile.Children.Add(new System.Windows.Controls.Image { Source = Image(s), Width = 84, Height = 84, Stretch = Stretch.Uniform, Margin = new Thickness(0, 4, 0, 4) });
                tile.Children.Add(new TextBlock { Text = s.Name, FontSize = 11, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxHeight = 44 });
                var item = new ListBoxItem { Content = tile, Tag = s.Id, ToolTip = s.Name + " · " + TrafficSigns.GroupName(s.Group), VerticalContentAlignment = VerticalAlignment.Top };
                list.Items.Add(item);
                if (s.Id == current)
                {
                    selected = item;
                }
            }

            if (selected != null)
            {
                list.SelectedItem = selected;
                list.ScrollIntoView(selected);
            }
            else if (list.Items.Count > 0)
            {
                list.SelectedIndex = 0;
            }
        }

        /// <summary>Lower case without diacritics, so "zabrana skretanja" also finds "Zabrana skretanja" and "pjesaci" finds "Pješaci".</summary>
        private static string Fold(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s.ToLowerInvariant())
            {
                sb.Append(c switch
                {
                    'č' or 'ć' => 'c',
                    'š' => 's',
                    'ž' => 'z',
                    'đ' => 'd',
                    _ => c,
                });
            }

            return sb.ToString();
        }
    }
}
