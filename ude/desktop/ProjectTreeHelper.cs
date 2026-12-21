using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Era.Ude.Core;

namespace Era.Ude.Desktop
{
    public static class ProjectTreeHelper
    {
        private static readonly SolidColorBrush DarkReadOnlyFileBrush = ThemeManager.BrushFromHex("#948E85");
        private static readonly SolidColorBrush LightReadOnlyFileBrush = ThemeManager.BrushFromHex("#6F6A62");

        public static void PopulateTree(TreeView tree, string workspaceRoot)
        {
            PopulateTree(tree, workspaceRoot, null);
        }

        public static void PopulateTree(TreeView tree, string workspaceRoot, UiPalette palette)
        {
            if (tree == null)
            {
                throw new ArgumentNullException("tree");
            }

            tree.Items.Clear();
            if (string.IsNullOrEmpty(workspaceRoot) || !Directory.Exists(workspaceRoot))
            {
                return;
            }

            ImageSource eraIcon = TryLoadTreeEraIcon(workspaceRoot);
            WorkspaceEntry rootEntry = EraWorkspaceService.ScanWorkspace(workspaceRoot);
            TreeViewItem rootItem = BuildNode(rootEntry, eraIcon, palette);
            rootItem.IsExpanded = true;
            tree.Items.Add(rootItem);
            // Read-only libraries (EDK, stdlib, nebulae) are not listed here; the EDK panel shows them.

            if (palette != null)
            {
                ApplyTreeTheme(tree, palette);
            }
        }

        public static void ApplyTreeTheme(TreeView tree, UiPalette palette)
        {
            if (tree == null || palette == null)
            {
                return;
            }

            tree.Background = palette.Panel;
            tree.Foreground = palette.Text;
            tree.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(tree, TextFormattingMode.Display);

            tree.Resources[SystemColors.HighlightBrushKey] = palette.AccentSoft;
            tree.Resources[SystemColors.HighlightTextBrushKey] = palette.Text;
            tree.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = palette.AccentSoft;
            tree.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = palette.Text;
            tree.Resources[SystemColors.ControlBrushKey] = palette.Panel;
            tree.Resources[SystemColors.ControlTextBrushKey] = palette.Text;

            Style itemStyle = CreateTreeViewItemStyle(palette);
            tree.ItemContainerStyle = itemStyle;
            tree.Resources[typeof(TreeViewItem)] = itemStyle;
            ApplyItemCollectionTheme(tree.Items, palette, itemStyle);
        }

        public static ImageSource TryLoadWindowIcon(string workspaceRoot)
        {
            return TryLoadIconWithFallback(workspaceRoot, "era-logo-128.png", "era-file.ico");
        }

        public static ImageSource TryLoadTreeEraIcon(string workspaceRoot)
        {
            return TryLoadIconWithFallback(workspaceRoot, "era-logo-16.png", "era-logo-32.png");
        }

        public static ImageSource TryLoadIconWithFallback(string workspaceRoot, string primaryFileName, string fallbackFileName)
        {
            ImageSource primary = TryLoadIcon(workspaceRoot, primaryFileName);
            if (primary != null)
            {
                return primary;
            }
            if (!string.IsNullOrEmpty(fallbackFileName))
            {
                return TryLoadIcon(workspaceRoot, fallbackFileName);
            }
            return null;
        }

        public static ImageSource TryLoadIcon(string workspaceRoot, string assetFileName)
        {
            string path = ResolveAssetPath(workspaceRoot, assetFileName);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string ResolveAssetPath(string workspaceRoot, string assetFileName)
        {
            if (string.IsNullOrEmpty(assetFileName))
            {
                return null;
            }

            string cur = string.IsNullOrEmpty(workspaceRoot) ? Environment.CurrentDirectory : Path.GetFullPath(workspaceRoot);
            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(cur); depth++)
            {
                string candidate = Path.Combine(cur, Path.Combine("assets", Path.Combine("icons", assetFileName)));
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }

            string baseCandidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Path.Combine("..", Path.Combine("..", Path.Combine("assets", Path.Combine("icons", assetFileName)))));
            if (File.Exists(baseCandidate))
            {
                return Path.GetFullPath(baseCandidate);
            }

            string eraRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(eraRoot))
            {
                string envCandidate = Path.Combine(eraRoot, Path.Combine("assets", Path.Combine("icons", assetFileName)));
                if (File.Exists(envCandidate))
                {
                    return Path.GetFullPath(envCandidate);
                }
            }

            return null;
        }

        private static void ApplyItemCollectionTheme(ItemCollection items, UiPalette palette, Style itemStyle)
        {
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i] as TreeViewItem;
                if (item == null)
                {
                    continue;
                }

                var entry = item.Tag as WorkspaceEntry;
                Brush itemBrush = ResolveEntryBrush(entry, palette);
                item.Style = itemStyle;
                item.Foreground = itemBrush;

                var panel = item.Header as StackPanel;
                if (panel != null)
                {
                    for (int c = 0; c < panel.Children.Count; c++)
                    {
                        var img = panel.Children[c] as Image;
                        if (img != null)
                        {
                            img.Opacity = (entry != null && entry.IsReadOnly) ? 0.80 : 1.0;
                            continue;
                        }

                        var tb = panel.Children[c] as TextBlock;
                        if (tb != null)
                        {
                            tb.ClearValue(TextBlock.ForegroundProperty);
                            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Display);
                        }
                    }
                }

                ApplyItemCollectionTheme(item.Items, palette, itemStyle);
            }
        }

        private static Style CreateTreeViewItemStyle(UiPalette palette)
        {
            var style = new Style(typeof(TreeViewItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 3, 6, 3)));
            style.Setters.Add(new Setter(FrameworkElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            var template = new ControlTemplate(typeof(TreeViewItem));
            var rootGrid = new FrameworkElementFactory(typeof(Grid));
            var rowHeader = new FrameworkElementFactory(typeof(RowDefinition));
            rowHeader.SetValue(RowDefinition.HeightProperty, GridLength.Auto);
            var rowItems = new FrameworkElementFactory(typeof(RowDefinition));
            rowItems.SetValue(RowDefinition.HeightProperty, GridLength.Auto);
            rootGrid.AppendChild(rowHeader);
            rootGrid.AppendChild(rowItems);

            var rowBorder = new FrameworkElementFactory(typeof(Border));
            rowBorder.Name = "Bd";
            rowBorder.SetValue(Grid.RowProperty, 0);
            rowBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            rowBorder.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            rowBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            rowBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            rowBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            rowBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 4, 1));
            rowBorder.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var innerGrid = new FrameworkElementFactory(typeof(Grid));
            var colExpander = new FrameworkElementFactory(typeof(ColumnDefinition));
            colExpander.SetValue(ColumnDefinition.WidthProperty, new GridLength(16));
            var colHeader = new FrameworkElementFactory(typeof(ColumnDefinition));
            colHeader.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            innerGrid.AppendChild(colExpander);
            innerGrid.AppendChild(colHeader);

            var expander = new FrameworkElementFactory(typeof(ToggleButton));
            expander.Name = "Expander";
            expander.SetValue(Grid.ColumnProperty, 0);
            expander.SetValue(UIElement.FocusableProperty, false);
            expander.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
            expander.SetValue(FrameworkElement.WidthProperty, 14.0);
            expander.SetValue(FrameworkElement.HeightProperty, 14.0);
            expander.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            expander.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            expander.SetValue(Control.TemplateProperty, CreateTreeExpanderTemplate(palette));

            var expandedBinding = new Binding("IsExpanded");
            expandedBinding.Mode = BindingMode.TwoWay;
            expandedBinding.RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent);
            expander.SetBinding(ToggleButton.IsCheckedProperty, expandedBinding);
            innerGrid.AppendChild(expander);

            var headerHost = new FrameworkElementFactory(typeof(ContentPresenter));
            headerHost.Name = "PART_Header";
            headerHost.SetValue(Grid.ColumnProperty, 1);
            headerHost.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            headerHost.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
            headerHost.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            headerHost.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            innerGrid.AppendChild(headerHost);

            rowBorder.AppendChild(innerGrid);
            rootGrid.AppendChild(rowBorder);

            var itemsHost = new FrameworkElementFactory(typeof(ItemsPresenter));
            itemsHost.Name = "ItemsHost";
            itemsHost.SetValue(Grid.RowProperty, 1);
            itemsHost.SetValue(FrameworkElement.MarginProperty, new Thickness(14, 0, 0, 0));
            rootGrid.AppendChild(itemsHost);

            template.VisualTree = rootGrid;

            var noItemsTrigger = new Trigger();
            noItemsTrigger.Property = ItemsControl.HasItemsProperty;
            noItemsTrigger.Value = false;
            noItemsTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Hidden, "Expander"));
            template.Triggers.Add(noItemsTrigger);

            var collapsedTrigger = new Trigger();
            collapsedTrigger.Property = TreeViewItem.IsExpandedProperty;
            collapsedTrigger.Value = false;
            collapsedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "ItemsHost"));
            template.Triggers.Add(collapsedTrigger);

            var hoverTrigger = new Trigger();
            hoverTrigger.SourceName = "Bd";
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "Bd"));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(hoverTrigger);

            var selectedTrigger = new Trigger();
            selectedTrigger.Property = TreeViewItem.IsSelectedProperty;
            selectedTrigger.Value = true;
            selectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.AccentSoft, "Bd"));
            selectedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, palette.Border, "Bd"));
            selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(selectedTrigger);

            var inactiveSelectedTrigger = new MultiTrigger();
            inactiveSelectedTrigger.Conditions.Add(new Condition(TreeViewItem.IsSelectedProperty, true));
            inactiveSelectedTrigger.Conditions.Add(new Condition(TreeViewItem.IsSelectionActiveProperty, false));
            inactiveSelectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PillSurface, "Bd"));
            inactiveSelectedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Transparent, "Bd"));
            inactiveSelectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(inactiveSelectedTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static ControlTemplate CreateTreeExpanderTemplate(UiPalette palette)
        {
            var template = new ControlTemplate(typeof(ToggleButton));
            var box = new FrameworkElementFactory(typeof(Border));
            box.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            box.SetValue(FrameworkElement.WidthProperty, 14.0);
            box.SetValue(FrameworkElement.HeightProperty, 14.0);

            var path = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            path.Name = "ExpandPath";
            path.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 1,0 L 5,4 L 1,8"));
            path.SetValue(System.Windows.Shapes.Shape.StrokeProperty, palette.Muted);
            path.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.5);
            path.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            path.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            path.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            path.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            box.AppendChild(path);
            template.VisualTree = box;

            var checkedTrigger = new Trigger();
            checkedTrigger.Property = ToggleButton.IsCheckedProperty;
            checkedTrigger.Value = true;
            checkedTrigger.Setters.Add(new Setter(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0,1 L 4,5 L 8,1"), "ExpandPath"));
            template.Triggers.Add(checkedTrigger);

            var hoverTrigger = new Trigger();
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(System.Windows.Shapes.Shape.StrokeProperty, palette.Accent, "ExpandPath"));
            template.Triggers.Add(hoverTrigger);

            return template;
        }

        private static SolidColorBrush ResolveReadOnlyFileBrush(UiPalette palette)
        {
            if (palette != null && palette.Mode == UiColorMode.Light)
            {
                return LightReadOnlyFileBrush;
            }
            return DarkReadOnlyFileBrush;
        }

        private static Brush ResolveEntryBrush(WorkspaceEntry entry, UiPalette palette)
        {
            if (entry == null)
            {
                return palette.Text;
            }
            if (entry.IsReadOnly)
            {
                return entry.IsDirectory ? palette.Muted : ResolveReadOnlyFileBrush(palette);
            }
            if (!entry.IsDirectory && string.Equals(Path.GetExtension(entry.Name), ".erab", StringComparison.OrdinalIgnoreCase))
            {
                return palette.Muted;
            }
            return palette.Text;
        }

        private static TreeViewItem BuildNode(WorkspaceEntry entry, ImageSource eraIcon, UiPalette palette)
        {
            var item = new TreeViewItem();
            Brush textBrush = palette != null ? ResolveEntryBrush(entry, palette) : null;
            if (textBrush != null)
            {
                item.Foreground = textBrush;
            }
            item.Header = BuildNodeHeader(entry, eraIcon);
            item.Tag = entry;
            item.IsExpanded = (!entry.IsReadOnly && entry.RelativePath.Length == 0) ||
                              string.Equals(entry.Name, "examples", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(entry.Name, "< ERA EDK 0.3 >", StringComparison.Ordinal);

            for (int i = 0; i < entry.Children.Count; i++)
            {
                item.Items.Add(BuildNode(entry.Children[i], eraIcon, palette));
            }
            return item;
        }

        private static object BuildNodeHeader(WorkspaceEntry entry, ImageSource eraIcon)
        {
            bool isEraSource = !entry.IsDirectory &&
                               string.Equals(Path.GetExtension(entry.Name), ".era", StringComparison.OrdinalIgnoreCase);
            string displayName = entry.IsDirectory
                ? entry.Name
                : (entry.IsReadOnly ? (entry.Name + " [RO]") : entry.Name);
            if (entry.IsDirectory && entry.RelativePath.StartsWith("<edk", StringComparison.Ordinal))
            {
                // Virtual EDK grouping nodes ("External Libraries", SDK version) stay plain text.
                return displayName;
            }
            if (!isEraSource || eraIcon == null)
            {
                // Folders and non-.era files get a small outline glyph so every row lines up.
                var plainRow = new StackPanel { Orientation = Orientation.Horizontal };
                var glyph = new TextBlock
                {
                    Text = entry.IsDirectory ? "\uE8B7" : "\uE7C3",
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 13,
                    Width = 16,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    Opacity = 0.7
                };
                plainRow.Children.Add(glyph);
                var plainLabel = new TextBlock
                {
                    Text = displayName,
                    VerticalAlignment = VerticalAlignment.Center
                };
                TextOptions.SetTextFormattingMode(plainLabel, TextFormattingMode.Display);
                plainRow.Children.Add(plainLabel);
                return plainRow;
            }

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            row.Children.Add(new Image
            {
                Source = eraIcon,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = entry.IsReadOnly ? 0.80 : 1.0
            });
            var label = new TextBlock
            {
                Text = displayName,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (entry.IsReadOnly)
            {
                label.ToolTip = entry.Name + " (Read-only EDK source)";
            }
            TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);
            row.Children.Add(label);
            return row;
        }
    }
}
