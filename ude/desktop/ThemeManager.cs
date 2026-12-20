using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Era.Ude.Desktop
{
    public enum UiColorMode
    {
        Dark = 0,
        Light = 1
    }

    public enum SyntaxThemeKind
    {
        EraNeon = 0,
        MonokaiShrimp = 1,
        NordFrost = 2,
        CleanDaylight = 3
    }

    public sealed class UiPalette
    {
        public UiColorMode Mode { get; private set; }
        public string ModeName { get; private set; }
        public SolidColorBrush Chrome { get; private set; }
        public SolidColorBrush Panel { get; private set; }
        public SolidColorBrush PanelHover { get; private set; }
        public SolidColorBrush Editor { get; private set; }
        public SolidColorBrush ActiveLine { get; private set; }
        public SolidColorBrush Border { get; private set; }
        public SolidColorBrush Text { get; private set; }
        public SolidColorBrush Muted { get; private set; }
        public SolidColorBrush Accent { get; private set; }
        public SolidColorBrush AccentFg { get; private set; }
        public SolidColorBrush AccentSoft { get; private set; }
        public SolidColorBrush Orange { get; private set; }
        public SolidColorBrush OrangeSoft { get; private set; }
        public SolidColorBrush Pass { get; private set; }
        public SolidColorBrush PassSoft { get; private set; }
        public SolidColorBrush Error { get; private set; }
        public SolidColorBrush ErrorSoft { get; private set; }
        public SolidColorBrush Brace { get; private set; }
        public SolidColorBrush RailSurface { get; private set; }
        public SolidColorBrush PillSurface { get; private set; }

        public UiPalette(
            UiColorMode mode,
            string modeName,
            string chromeHex,
            string panelHex,
            string panelHoverHex,
            string editorHex,
            string activeLineHex,
            string borderHex,
            string textHex,
            string mutedHex,
            string accentHex,
            string accentFgHex,
            string accentSoftHex,
            string orangeHex,
            string orangeSoftHex,
            string passHex,
            string passSoftHex,
            string errorHex,
            string errorSoftHex,
            string braceHex)
        {
            Mode = mode;
            ModeName = modeName;
            Chrome = ThemeManager.BrushFromHex(chromeHex);
            Panel = ThemeManager.BrushFromHex(panelHex);
            PanelHover = ThemeManager.BrushFromHex(panelHoverHex);
            Editor = ThemeManager.BrushFromHex(editorHex);
            ActiveLine = ThemeManager.BrushFromHex(activeLineHex);
            Border = ThemeManager.BrushFromHex(borderHex);
            Text = ThemeManager.BrushFromHex(textHex);
            Muted = ThemeManager.BrushFromHex(mutedHex);
            Accent = ThemeManager.BrushFromHex(accentHex);
            AccentFg = ThemeManager.BrushFromHex(accentFgHex);
            AccentSoft = ThemeManager.BrushFromHex(accentSoftHex);
            Orange = ThemeManager.BrushFromHex(orangeHex);
            OrangeSoft = ThemeManager.BrushFromHex(orangeSoftHex);
            Pass = ThemeManager.BrushFromHex(passHex);
            PassSoft = ThemeManager.BrushFromHex(passSoftHex);
            Error = ThemeManager.BrushFromHex(errorHex);
            ErrorSoft = ThemeManager.BrushFromHex(errorSoftHex);
            Brace = ThemeManager.BrushFromHex(braceHex);
            RailSurface = ThemeManager.BrushFromHex(mode == UiColorMode.Light ? "#E9EEF5" : "#080B11");
            PillSurface = ThemeManager.BrushFromHex(mode == UiColorMode.Light ? "#E6ECF4" : "#171F2E");
        }

        public UiPalette(
            UiColorMode mode,
            string modeName,
            string chromeHex,
            string panelHex,
            string panelHoverHex,
            string editorHex,
            string activeLineHex,
            string borderHex,
            string textHex,
            string mutedHex,
            string accentHex,
            string accentFgHex,
            string accentSoftHex,
            string orangeHex,
            string orangeSoftHex,
            string passHex,
            string passSoftHex,
            string errorHex,
            string errorSoftHex,
            string braceHex,
            string railSurfaceHex,
            string pillSurfaceHex)
            : this(
                mode,
                modeName,
                chromeHex,
                panelHex,
                panelHoverHex,
                editorHex,
                activeLineHex,
                borderHex,
                textHex,
                mutedHex,
                accentHex,
                accentFgHex,
                accentSoftHex,
                orangeHex,
                orangeSoftHex,
                passHex,
                passSoftHex,
                errorHex,
                errorSoftHex,
                braceHex)
        {
            RailSurface = ThemeManager.BrushFromHex(railSurfaceHex);
            PillSurface = ThemeManager.BrushFromHex(pillSurfaceHex);
        }
    }

    public sealed class SyntaxPalette
    {
        public SyntaxThemeKind Kind { get; private set; }
        public string DisplayName { get; private set; }
        public SolidColorBrush Keyword { get; private set; }
        public SolidColorBrush Type { get; private set; }
        public SolidColorBrush String { get; private set; }
        public SolidColorBrush Number { get; private set; }
        public SolidColorBrush Function { get; private set; }
        public SolidColorBrush Comment { get; private set; }
        public SolidColorBrush Operator { get; private set; }

        public SyntaxPalette(
            SyntaxThemeKind kind,
            string displayName,
            string keywordHex,
            string typeHex,
            string stringHex,
            string numberHex,
            string functionHex,
            string commentHex,
            string operatorHex)
        {
            Kind = kind;
            DisplayName = displayName;
            Keyword = ThemeManager.BrushFromHex(keywordHex);
            Type = ThemeManager.BrushFromHex(typeHex);
            String = ThemeManager.BrushFromHex(stringHex);
            Number = ThemeManager.BrushFromHex(numberHex);
            Function = ThemeManager.BrushFromHex(functionHex);
            Comment = ThemeManager.BrushFromHex(commentHex);
            Operator = ThemeManager.BrushFromHex(operatorHex);
        }
    }

    public static class ThemeManager
    {
        private static readonly UiPalette DarkUi = new UiPalette(
            UiColorMode.Dark,
            "Dark",
            "#0A0D14",
            "#111722",
            "#171F2E",
            "#0E141E",
            "#162030",
            "#202A38",
            "#EEF4FB",
            "#8D9BAD",
            "#63E5DA",
            "#00201E",
            "#0B3332",
            "#F26522",
            "#3B1808",
            "#80E0AA",
            "#0B2E1E",
            "#FF7A7A",
            "#3B1216",
            "#233247",
            "#080B11",
            "#171F2E");

        private static readonly UiPalette LightUi = new UiPalette(
            UiColorMode.Light,
            "Light",
            "#F3F6FA",
            "#FFFFFF",
            "#EBF0F6",
            "#FAFBFD",
            "#EEF4FB",
            "#D7E0EC",
            "#111827",
            "#5A667A",
            "#0D9488",
            "#FFFFFF",
            "#CCFBF1",
            "#EA580C",
            "#FFEDD5",
            "#15803D",
            "#DCFCE7",
            "#DC2626",
            "#FEE2E2",
            "#CBD5E1",
            "#E9EEF5",
            "#E6ECF4");

        private static readonly SyntaxPalette EraNeonSyntax = new SyntaxPalette(
            SyntaxThemeKind.EraNeon,
            "ERA Neon",
            "#F26522",
            "#63E5DA",
            "#80E0AA",
            "#FFB599",
            "#7DD3FC",
            "#7E91AB",
            "#CBD5E1");

        private static readonly SyntaxPalette MonokaiShrimpSyntax = new SyntaxPalette(
            SyntaxThemeKind.MonokaiShrimp,
            "Monokai Shrimp",
            "#FF6E67",
            "#63E5DA",
            "#F1FA8C",
            "#BD93F9",
            "#50FA7B",
            "#8C99A6",
            "#F8F8F2");

        private static readonly SyntaxPalette NordFrostSyntax = new SyntaxPalette(
            SyntaxThemeKind.NordFrost,
            "Nord Frost",
            "#81A1C1",
            "#8FBCBB",
            "#A3BE8C",
            "#B48EAD",
            "#88C0D0",
            "#8190A8",
            "#D8DEE9");

        private static readonly SyntaxPalette CleanDaylightSyntax = new SyntaxPalette(
            SyntaxThemeKind.CleanDaylight,
            "Clean Daylight",
            "#4338CA",
            "#0D9488",
            "#15803D",
            "#EA580C",
            "#0369A1",
            "#64748B",
            "#334155");

        public static UiPalette GetUiPalette(UiColorMode mode)
        {
            return mode == UiColorMode.Light ? LightUi : DarkUi;
        }

        public static SyntaxPalette GetSyntaxPalette(SyntaxThemeKind kind)
        {
            switch (kind)
            {
                case SyntaxThemeKind.MonokaiShrimp:
                    return MonokaiShrimpSyntax;
                case SyntaxThemeKind.NordFrost:
                    return NordFrostSyntax;
                case SyntaxThemeKind.CleanDaylight:
                    return CleanDaylightSyntax;
                case SyntaxThemeKind.EraNeon:
                default:
                    return EraNeonSyntax;
            }
        }

        public static SyntaxThemeKind[] GetAllSyntaxThemes()
        {
            return new SyntaxThemeKind[]
            {
                SyntaxThemeKind.EraNeon,
                SyntaxThemeKind.MonokaiShrimp,
                SyntaxThemeKind.NordFrost,
                SyntaxThemeKind.CleanDaylight
            };
        }

        public static string GetDisplayName(SyntaxThemeKind kind)
        {
            return GetSyntaxPalette(kind).DisplayName;
        }

        public static string GetModeName(UiColorMode mode)
        {
            return GetUiPalette(mode).ModeName;
        }

        public static SyntaxThemeKind ResolveAutoSyntaxTheme(UiColorMode targetMode, SyntaxThemeKind currentSyntax)
        {
            if (targetMode == UiColorMode.Light)
            {
                return SyntaxThemeKind.CleanDaylight;
            }
            if (currentSyntax == SyntaxThemeKind.CleanDaylight)
            {
                return SyntaxThemeKind.EraNeon;
            }
            return currentSyntax;
        }

        public static SolidColorBrush BrushFromHex(string hex)
        {
            if (string.IsNullOrEmpty(hex))
            {
                throw new ArgumentException("Hex color must not be empty.", "hex");
            }
            string raw = hex[0] == '#' ? hex.Substring(1) : hex;
            if (raw.Length != 6)
            {
                throw new ArgumentException("Expected 6-digit hex color: " + hex, "hex");
            }
            byte r = byte.Parse(raw.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte g = byte.Parse(raw.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte b = byte.Parse(raw.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public static string BrushToHex(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null)
            {
                return string.Empty;
            }
            Color c = solid.Color;
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        public static Style CreateComboBoxStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            Style itemStyle = CreateComboBoxItemStyle(palette);

            var style = new Style(typeof(ComboBox));
            style.Setters.Add(new Setter(Control.BackgroundProperty, palette.Chrome));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, palette.Border));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 3, 6, 3)));
            style.Setters.Add(new Setter(FrameworkElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));
            style.Resources[typeof(ComboBoxItem)] = itemStyle;

            var template = new ControlTemplate(typeof(ComboBox));
            var rootGrid = new FrameworkElementFactory(typeof(Grid));
            rootGrid.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var toggleFactory = new FrameworkElementFactory(typeof(ToggleButton));
            toggleFactory.Name = "ToggleButton";
            toggleFactory.SetValue(Control.TemplateProperty, CreateComboToggleTemplate(palette));
            toggleFactory.SetValue(UIElement.FocusableProperty, false);
            toggleFactory.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
            toggleFactory.SetValue(Control.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            toggleFactory.SetValue(Control.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            toggleFactory.SetValue(Control.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));

            var dropDownBinding = new Binding("IsDropDownOpen");
            dropDownBinding.Mode = BindingMode.TwoWay;
            dropDownBinding.RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent);
            toggleFactory.SetBinding(ToggleButton.IsCheckedProperty, dropDownBinding);
            rootGrid.AppendChild(toggleFactory);

            var contentSite = new FrameworkElementFactory(typeof(ContentPresenter));
            contentSite.Name = "ContentSite";
            contentSite.SetValue(UIElement.IsHitTestVisibleProperty, false);
            contentSite.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            contentSite.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            contentSite.SetValue(ContentPresenter.ContentTemplateSelectorProperty, new TemplateBindingExtension(ItemsControl.ItemTemplateSelectorProperty));
            contentSite.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 3, 22, 3));
            contentSite.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            contentSite.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            rootGrid.AppendChild(contentSite);

            var popup = new FrameworkElementFactory(typeof(Popup));
            popup.Name = "Popup";
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(UIElement.FocusableProperty, false);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Slide);

            var dropGrid = new FrameworkElementFactory(typeof(Grid));
            dropGrid.Name = "DropDown";
            dropGrid.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            dropGrid.SetValue(FrameworkElement.MinWidthProperty, new TemplateBindingExtension(FrameworkElement.ActualWidthProperty));
            dropGrid.SetValue(FrameworkElement.MaxHeightProperty, new TemplateBindingExtension(ComboBox.MaxDropDownHeightProperty));

            var dropBorder = new FrameworkElementFactory(typeof(Border));
            dropBorder.Name = "DropDownBorder";
            dropBorder.SetValue(Border.BackgroundProperty, palette.Panel);
            dropBorder.SetValue(Border.BorderBrushProperty, palette.Border);
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            dropBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
            dropBorder.SetValue(Border.PaddingProperty, new Thickness(2));

            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            scroll.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);

            var itemsHost = new FrameworkElementFactory(typeof(StackPanel));
            itemsHost.SetValue(Panel.IsItemsHostProperty, true);
            itemsHost.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Contained);

            scroll.AppendChild(itemsHost);
            dropBorder.AppendChild(scroll);
            dropGrid.AppendChild(dropBorder);
            popup.AppendChild(dropGrid);
            rootGrid.AppendChild(popup);

            template.VisualTree = rootGrid;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style CreateComboBoxItemStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            var style = new Style(typeof(ComboBoxItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            var template = new ControlTemplate(typeof(ComboBoxItem));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "ItemBorder";
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger();
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "ItemBorder"));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(hoverTrigger);

            var highlightTrigger = new Trigger();
            highlightTrigger.Property = ComboBoxItem.IsHighlightedProperty;
            highlightTrigger.Value = true;
            highlightTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "ItemBorder"));
            highlightTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(highlightTrigger);

            var selectedTrigger = new Trigger();
            selectedTrigger.Property = Selector.IsSelectedProperty;
            selectedTrigger.Value = true;
            selectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.AccentSoft, "ItemBorder"));
            selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(selectedTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static void ApplyContextMenuTheme(ContextMenu menu, UiPalette ui)
        {
            if (menu == null)
            {
                return;
            }

            UiPalette palette = ui ?? DarkUi;
            Style itemStyle = CreateMenuItemStyle(palette);
            Style separatorStyle = CreateMenuSeparatorStyle(palette);

            var menuStyle = new Style(typeof(ContextMenu));
            menuStyle.Setters.Add(new Setter(Control.BackgroundProperty, palette.Panel));
            menuStyle.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            menuStyle.Setters.Add(new Setter(Control.BorderBrushProperty, palette.Border));
            menuStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            menuStyle.Setters.Add(new Setter(ContextMenu.HasDropShadowProperty, true));
            menuStyle.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));

            var template = new ControlTemplate(typeof(ContextMenu));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(4));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);

            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            items.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            scroll.AppendChild(items);
            borderFactory.AppendChild(scroll);
            template.VisualTree = borderFactory;
            menuStyle.Setters.Add(new Setter(Control.TemplateProperty, template));

            menu.Style = menuStyle;
            menu.Background = palette.Panel;
            menu.Foreground = palette.Text;
            menu.BorderBrush = palette.Border;
            menu.BorderThickness = new Thickness(1);
            menu.ItemContainerStyle = itemStyle;
            menu.Resources[typeof(MenuItem)] = itemStyle;
            menu.Resources[typeof(Separator)] = separatorStyle;

            ApplyMenuItemsRecursive(menu.Items, palette, itemStyle, separatorStyle);
        }

        public static Style CreateMenuItemStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            Style separatorStyle = CreateMenuSeparatorStyle(palette);

            var style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Resources[typeof(Separator)] = separatorStyle;

            var template = new ControlTemplate(typeof(MenuItem));
            var outerGrid = new FrameworkElementFactory(typeof(Grid));
            outerGrid.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var rowBorder = new FrameworkElementFactory(typeof(Border));
            rowBorder.Name = "Bg";
            rowBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            rowBorder.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            rowBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            rowBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            rowBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var rowGrid = new FrameworkElementFactory(typeof(Grid));
            var colIcon = new FrameworkElementFactory(typeof(ColumnDefinition));
            colIcon.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var colHeader = new FrameworkElementFactory(typeof(ColumnDefinition));
            colHeader.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var colGesture = new FrameworkElementFactory(typeof(ColumnDefinition));
            colGesture.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var colArrow = new FrameworkElementFactory(typeof(ColumnDefinition));
            colArrow.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            rowGrid.AppendChild(colIcon);
            rowGrid.AppendChild(colHeader);
            rowGrid.AppendChild(colGesture);
            rowGrid.AppendChild(colArrow);

            var iconHost = new FrameworkElementFactory(typeof(ContentPresenter));
            iconHost.Name = "Icon";
            iconHost.SetValue(Grid.ColumnProperty, 0);
            iconHost.SetValue(ContentPresenter.ContentSourceProperty, "Icon");
            iconHost.SetValue(FrameworkElement.WidthProperty, 16.0);
            iconHost.SetValue(FrameworkElement.HeightProperty, 16.0);
            iconHost.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            iconHost.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            rowGrid.AppendChild(iconHost);

            var checkMark = new FrameworkElementFactory(typeof(Path));
            checkMark.Name = "CheckMark";
            checkMark.SetValue(Grid.ColumnProperty, 0);
            checkMark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            checkMark.SetValue(Path.DataProperty, Geometry.Parse("M 1,4 L 4,7 L 9,1"));
            checkMark.SetValue(Shape.StrokeProperty, palette.Accent);
            checkMark.SetValue(Shape.StrokeThicknessProperty, 1.6);
            checkMark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            checkMark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            checkMark.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
            checkMark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            checkMark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            rowGrid.AppendChild(checkMark);

            var headerHost = new FrameworkElementFactory(typeof(ContentPresenter));
            headerHost.Name = "HeaderHost";
            headerHost.SetValue(Grid.ColumnProperty, 1);
            headerHost.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            headerHost.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            headerHost.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            rowGrid.AppendChild(headerHost);

            var gestureText = new FrameworkElementFactory(typeof(TextBlock));
            gestureText.Name = "GestureText";
            gestureText.SetValue(Grid.ColumnProperty, 2);
            gestureText.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(MenuItem.InputGestureTextProperty));
            gestureText.SetValue(TextBlock.ForegroundProperty, palette.Muted);
            gestureText.SetValue(TextBlock.FontSizeProperty, 11.0);
            gestureText.SetValue(FrameworkElement.MarginProperty, new Thickness(20, 0, 2, 0));
            gestureText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            rowGrid.AppendChild(gestureText);

            var submenuArrow = new FrameworkElementFactory(typeof(Path));
            submenuArrow.Name = "SubmenuArrow";
            submenuArrow.SetValue(Grid.ColumnProperty, 3);
            submenuArrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            submenuArrow.SetValue(Path.DataProperty, Geometry.Parse("M 0,0 L 4,3.5 L 0,7 Z"));
            submenuArrow.SetValue(Shape.FillProperty, palette.Muted);
            submenuArrow.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 0, 0));
            submenuArrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            rowGrid.AppendChild(submenuArrow);

            rowBorder.AppendChild(rowGrid);
            outerGrid.AppendChild(rowBorder);

            var popup = new FrameworkElementFactory(typeof(Popup));
            popup.Name = "PART_Popup";
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(UIElement.FocusableProperty, false);
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Right);
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(MenuItem.IsSubmenuOpenProperty));
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);

            var subBorder = new FrameworkElementFactory(typeof(Border));
            subBorder.Name = "SubmenuBorder";
            subBorder.SetValue(Border.BackgroundProperty, palette.Panel);
            subBorder.SetValue(Border.BorderBrushProperty, palette.Border);
            subBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            subBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            subBorder.SetValue(Border.PaddingProperty, new Thickness(4));
            subBorder.SetValue(FrameworkElement.MinWidthProperty, 190.0);

            var subScroll = new FrameworkElementFactory(typeof(ScrollViewer));
            subScroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            subScroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            subScroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);

            var subItems = new FrameworkElementFactory(typeof(ItemsPresenter));
            subItems.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            subScroll.AppendChild(subItems);
            subBorder.AppendChild(subScroll);
            popup.AppendChild(subBorder);
            outerGrid.AppendChild(popup);

            template.VisualTree = outerGrid;

            var topHeaderTrigger = new Trigger();
            topHeaderTrigger.Property = MenuItem.RoleProperty;
            topHeaderTrigger.Value = MenuItemRole.TopLevelHeader;
            topHeaderTrigger.Setters.Add(new Setter(Popup.PlacementProperty, PlacementMode.Bottom, "PART_Popup"));
            topHeaderTrigger.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(10, 4, 10, 4), "Bg"));
            topHeaderTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "GestureText"));
            topHeaderTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "Icon"));
            template.Triggers.Add(topHeaderTrigger);

            var topItemTrigger = new Trigger();
            topItemTrigger.Property = MenuItem.RoleProperty;
            topItemTrigger.Value = MenuItemRole.TopLevelItem;
            topItemTrigger.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(10, 4, 10, 4), "Bg"));
            topItemTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "GestureText"));
            topItemTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "Icon"));
            template.Triggers.Add(topItemTrigger);

            var subHeaderTrigger = new Trigger();
            subHeaderTrigger.Property = MenuItem.RoleProperty;
            subHeaderTrigger.Value = MenuItemRole.SubmenuHeader;
            subHeaderTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            template.Triggers.Add(subHeaderTrigger);

            var noIconTrigger = new Trigger();
            noIconTrigger.Property = MenuItem.IconProperty;
            noIconTrigger.Value = null;
            noIconTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "Icon"));
            template.Triggers.Add(noIconTrigger);

            var noGestureTrigger = new Trigger();
            noGestureTrigger.Property = MenuItem.InputGestureTextProperty;
            noGestureTrigger.Value = string.Empty;
            noGestureTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "GestureText"));
            template.Triggers.Add(noGestureTrigger);

            var checkedTrigger = new Trigger();
            checkedTrigger.Property = MenuItem.IsCheckedProperty;
            checkedTrigger.Value = true;
            checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
            checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "Icon"));
            template.Triggers.Add(checkedTrigger);

            var highlightTrigger = new Trigger();
            highlightTrigger.Property = MenuItem.IsHighlightedProperty;
            highlightTrigger.Value = true;
            highlightTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "Bg"));
            highlightTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, palette.Border, "Bg"));
            highlightTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Accent));
            highlightTrigger.Setters.Add(new Setter(Shape.FillProperty, palette.Accent, "SubmenuArrow"));
            template.Triggers.Add(highlightTrigger);

            var openTrigger = new Trigger();
            openTrigger.Property = MenuItem.IsSubmenuOpenProperty;
            openTrigger.Value = true;
            openTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "Bg"));
            openTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, palette.Border, "Bg"));
            openTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Accent));
            template.Triggers.Add(openTrigger);

            var disabledTrigger = new Trigger();
            disabledTrigger.Property = UIElement.IsEnabledProperty;
            disabledTrigger.Value = false;
            disabledTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Muted));
            template.Triggers.Add(disabledTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style CreateTopMenuStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            Style itemStyle = CreateMenuItemStyle(palette);
            Style separatorStyle = CreateMenuSeparatorStyle(palette);

            var style = new Style(typeof(Menu));
            style.Setters.Add(new Setter(Control.BackgroundProperty, palette.Chrome));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, palette.Border));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 2, 6, 2)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));
            style.Resources[typeof(MenuItem)] = itemStyle;
            style.Resources[typeof(Separator)] = separatorStyle;

            var template = new ControlTemplate(typeof(Menu));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var itemsPresenter = new FrameworkElementFactory(typeof(ItemsPresenter));
            itemsPresenter.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            borderFactory.AppendChild(itemsPresenter);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style CreateRailButtonStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 32.0));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 32.0));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Muted));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(FrameworkElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(UIElement.FocusableProperty, false));

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "RailBorder";
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger();
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "RailBorder"));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            template.Triggers.Add(hoverTrigger);

            var pressedTrigger = new Trigger();
            pressedTrigger.Property = ButtonBase.IsPressedProperty;
            pressedTrigger.Value = true;
            pressedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.AccentSoft, "RailBorder"));
            pressedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, palette.Accent));
            template.Triggers.Add(pressedTrigger);

            var disabledTrigger = new Trigger();
            disabledTrigger.Property = UIElement.IsEnabledProperty;
            disabledTrigger.Value = false;
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabledTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style CreatePillTabButtonStyle(UiPalette ui)
        {
            UiPalette palette = ui ?? DarkUi;
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, palette.PillSurface));
            style.Setters.Add(new Setter(Control.ForegroundProperty, palette.Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 4, 10, 4)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(FrameworkElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(UIElement.FocusableProperty, false));

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "PillBorder";
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var innerGrid = new FrameworkElementFactory(typeof(Grid));
            var hoverOverlay = new FrameworkElementFactory(typeof(Border));
            hoverOverlay.Name = "HoverOverlay";
            hoverOverlay.SetValue(Border.BackgroundProperty, palette.Text);
            hoverOverlay.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            hoverOverlay.SetValue(UIElement.OpacityProperty, 0.0);
            hoverOverlay.SetValue(UIElement.IsHitTestVisibleProperty, false);
            hoverOverlay.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            innerGrid.AppendChild(hoverOverlay);

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            innerGrid.AppendChild(contentFactory);

            borderFactory.AppendChild(innerGrid);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger();
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, palette.Mode == UiColorMode.Light ? 0.06 : 0.08, "HoverOverlay"));
            template.Triggers.Add(hoverTrigger);

            var pressedTrigger = new Trigger();
            pressedTrigger.Property = ButtonBase.IsPressedProperty;
            pressedTrigger.Value = true;
            pressedTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, palette.Mode == UiColorMode.Light ? 0.11 : 0.14, "HoverOverlay"));
            template.Triggers.Add(pressedTrigger);

            var disabledTrigger = new Trigger();
            disabledTrigger.Property = UIElement.IsEnabledProperty;
            disabledTrigger.Value = false;
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabledTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static ControlTemplate CreateComboToggleTemplate(UiPalette palette)
        {
            var template = new ControlTemplate(typeof(ToggleButton));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "ToggleBorder";
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);

            var grid = new FrameworkElementFactory(typeof(Grid));
            var colContent = new FrameworkElementFactory(typeof(ColumnDefinition));
            colContent.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var colArrow = new FrameworkElementFactory(typeof(ColumnDefinition));
            colArrow.SetValue(ColumnDefinition.WidthProperty, new GridLength(20));
            grid.AppendChild(colContent);
            grid.AppendChild(colArrow);

            var arrow = new FrameworkElementFactory(typeof(Path));
            arrow.Name = "Arrow";
            arrow.SetValue(Grid.ColumnProperty, 1);
            arrow.SetValue(Path.DataProperty, Geometry.Parse("M 0,0 L 3.5,3.5 L 7,0"));
            arrow.SetValue(Shape.StrokeProperty, palette.Muted);
            arrow.SetValue(Shape.StrokeThicknessProperty, 1.5);
            arrow.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            arrow.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(arrow);

            borderFactory.AppendChild(grid);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger();
            hoverTrigger.Property = UIElement.IsMouseOverProperty;
            hoverTrigger.Value = true;
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "ToggleBorder"));
            hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, palette.Accent, "ToggleBorder"));
            hoverTrigger.Setters.Add(new Setter(Shape.StrokeProperty, palette.Accent, "Arrow"));
            template.Triggers.Add(hoverTrigger);

            var checkedTrigger = new Trigger();
            checkedTrigger.Property = ToggleButton.IsCheckedProperty;
            checkedTrigger.Value = true;
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, palette.PanelHover, "ToggleBorder"));
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, palette.Accent, "ToggleBorder"));
            checkedTrigger.Setters.Add(new Setter(Shape.StrokeProperty, palette.Accent, "Arrow"));
            template.Triggers.Add(checkedTrigger);

            return template;
        }

        private static Style CreateMenuSeparatorStyle(UiPalette palette)
        {
            var style = new Style(typeof(Separator));
            var template = new ControlTemplate(typeof(Separator));
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(FrameworkElement.HeightProperty, 1.0);
            line.SetValue(Border.BackgroundProperty, palette.Border);
            line.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4));
            line.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            template.VisualTree = line;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static void ApplyMenuItemsRecursive(ItemCollection items, UiPalette palette, Style itemStyle, Style separatorStyle)
        {
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                var menuItem = items[i] as MenuItem;
                if (menuItem != null)
                {
                    menuItem.Style = itemStyle;
                    menuItem.Foreground = palette.Text;
                    menuItem.ItemContainerStyle = itemStyle;
                    menuItem.Resources[typeof(MenuItem)] = itemStyle;
                    menuItem.Resources[typeof(Separator)] = separatorStyle;
                    ApplyMenuItemsRecursive(menuItem.Items, palette, itemStyle, separatorStyle);
                    continue;
                }

                var sep = items[i] as Separator;
                if (sep != null)
                {
                    sep.Style = separatorStyle;
                }
            }
        }
    }
}
