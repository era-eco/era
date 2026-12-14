using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Era.Ude.Core;
using Microsoft.Win32;

namespace Era.Ude.Desktop
{
    public sealed class EraIdeWindow : Window
    {
        private enum StatusBadgeKind
        {
            Ready = 0,
            Pass = 1,
            ReaderMode = 2,
            Error = 3
        }

        private sealed class OpenEditorTab
        {
            public string Key;
            public string FilePath;
            public string Title;
            public string Content;
            public bool IsDirty;
            public bool IsReadOnly;
            public int CaretIndex;
        }

        private sealed class EdkModuleRowInfo
        {
            public string ModuleName;
            public string Version;
            public string FilesSummary;
            public WorkspaceEntry Entry;
        }

        private string _workspaceRoot;
        private string _currentFilePath;
        private bool _isDirty;
        private bool _isReadOnlyFile;
        private bool _suppressTextEvents;
        private bool _suppressThemeEvents;

        private UiColorMode _colorMode;
        private SyntaxThemeKind _syntaxTheme;
        private double _editorFontSize;
        private bool _wordWrapEnabled;
        private int _lastCursorLine;
        private int _lastCursorCol;
        private int _untitledCounter;
        private string _activeSymbolName;
        private string _breadcrumbPlainText;

        private StatusBadgeKind _badgeKind;
        private string _badgeLabel;

        private readonly List<OpenEditorTab> _openTabs;
        private OpenEditorTab _activeTab;
        private readonly List<EdkModuleRowInfo> _discoveredEdkModules;
        private readonly List<string> _recentFiles;

        private readonly List<Button> _toolbarButtons;
        private readonly List<TextBlock> _edkHeaderTexts;

        private readonly Border _menuBarBorder;
        private readonly Menu _mainMenu;
        private readonly MenuItem _fileMenuItem;
        private readonly MenuItem _newFromTemplateMenuItem;
        private readonly MenuItem _recentFilesMenuItem;
        private readonly MenuItem _editMenuItem;
        private readonly MenuItem _samplesMenuItem;
        private readonly MenuItem _buildRunMenuItem;
        private readonly MenuItem _viewMenuItem;
        private readonly MenuItem _syntaxThemeMenuItem;

        private readonly Border _topBar;
        private readonly TextBlock _brandTitle;
        private readonly Border _versionPill;
        private readonly TextBlock _versionPillText;
        private readonly Border _toolbarSeparator;
        private readonly Button _runButton;

        private readonly Border _themeBoxBorder;
        private readonly TextBlock _themeLabel;
        private readonly ComboBox _syntaxThemeCombo;
        private readonly Border _modeSwitchBorder;
        private readonly Button _darkModeBtn;
        private readonly Button _lightModeBtn;
        private readonly Border _badgeBorder;
        private readonly TextBlock _badgeText;

        private readonly Grid _leftGrid;
        private readonly Border _explorerHeader;
        private readonly TextBlock _explorerHeaderText;
        private readonly TreeView _fileTree;
        private readonly Border _outlineHeader;
        private readonly TextBlock _outlineHeaderText;
        private readonly ListBox _outlineList;
        private readonly GridSplitter _vSplit;
        private readonly GridSplitter _hSplit;

        private readonly Border _tabStripBar;
        private readonly StackPanel _openTabsPanel;
        private readonly Button _fontDecBtn;
        private readonly Button _fontIncBtn;
        private readonly Button _wrapToggleBtn;

        private readonly Border _breadcrumbBar;
        private readonly StackPanel _breadcrumbPanel;

        private readonly Border _syntaxLegendBar;
        private readonly TextBlock _legendTitleText;
        private readonly TextBlock _legendKwText;
        private readonly TextBlock _legendTypeText;
        private readonly TextBlock _legendStrText;
        private readonly TextBlock _legendNumText;
        private readonly TextBlock _legendFnText;
        private readonly TextBlock _legendCmtText;
        private readonly TextBlock _legendOpText;

        private readonly Grid _editorContainer;
        private readonly Border _gutterBorder;
        private readonly Border _editorBackdropBorder;
        private readonly Grid _editorStageGrid;
        private readonly Canvas _activeLineCanvas;
        private readonly Border _activeLineBand;
        private readonly ScrollViewer _highlightScroll;
        private readonly TextBlock _highlightBlock;
        private readonly TextBox _editor;
        private readonly TextBlock _lineNumbers;
        private readonly ScrollViewer _lineNumberScroll;
        private ScrollViewer _editorScroll;

        private readonly Border _dockBorder;
        private readonly Grid _dockGrid;
        private readonly Button _clearConsoleBtn;
        private readonly TabControl _bottomTabs;
        private readonly TabItem _consoleTab;
        private readonly TabItem _diagnosticsTab;
        private readonly TabItem _bytecodeTab;
        private readonly TabItem _edkModulesTab;
        private readonly TextBox _consoleBox;
        private readonly ListBox _diagnosticsList;
        private readonly TextBox _bytecodeBox;
        private readonly Grid _edkModulesContainer;
        private readonly Border _edkHeaderBorder;
        private readonly ListBox _edkModulesList;

        private readonly Border _statusBar;
        private readonly TextBlock _statusText;
        private readonly TextBlock _cursorText;

        private readonly DispatcherTimer _analyzeTimer;

        private readonly Style _flatButtonStyle;
        private readonly Style _pillButtonStyle;
        private readonly Style _editorTabButtonStyle;
        private readonly Style _dockTabItemStyle;
        private readonly Style _overlayEditorStyle;

        public UiColorMode CurrentColorMode { get { return _colorMode; } }
        public SyntaxThemeKind CurrentSyntaxTheme { get { return _syntaxTheme; } }
        public double EditorFontSize { get { return _editorFontSize; } }
        public bool WordWrapEnabled { get { return _wordWrapEnabled; } }
        public int OpenFileTabCount { get { return _openTabs.Count; } }
        public string ActiveFileTabTitle { get { return _activeTab != null ? _activeTab.Title : string.Empty; } }
        public int DockTabCount { get { return _bottomTabs.Items.Count; } }
        public int SelectedDockTabIndex { get { return _bottomTabs.SelectedIndex; } }
        public int EdkModuleCount { get { return _discoveredEdkModules.Count; } }
        public string StatusBarRightText { get { return _cursorText.Text; } }
        public string StatusBadgeText { get { return _badgeText.Text; } }
        public string BreadcrumbText { get { return _breadcrumbPlainText; } }
        public Brush EditorBackgroundBrush { get { return _editorBackdropBorder.Background; } }
        public Brush RunButtonBackgroundBrush { get { return _runButton.Background; } }
        public Brush KeywordLegendBrush { get { return _legendKwText.Foreground; } }
        public int RecentFileCount { get { return _recentFiles.Count; } }
        public string WorkspaceRootPath { get { return _workspaceRoot; } }
        public int ActiveHighlightRunCount { get { return _highlightBlock.Inlines.Count; } }
        public int MenuCount { get { return _mainMenu.Items.Count; } }
        public bool IsEditorSyntaxHighlighted { get { return _highlightBlock.Inlines.Count > 0; } }
        public string ConsoleText { get { return _consoleBox.Text; } }
        public string EditorText { get { return _editor.Text; } }

        public EraIdeWindow(string workspaceRoot)
        {
            _workspaceRoot = string.IsNullOrEmpty(workspaceRoot) ? Environment.CurrentDirectory : System.IO.Path.GetFullPath(workspaceRoot);
            _colorMode = UiColorMode.Dark;
            _syntaxTheme = SyntaxThemeKind.EraNeon;
            _editorFontSize = EditorHelper.DefaultFontSize;
            _wordWrapEnabled = false;
            _lastCursorLine = 1;
            _lastCursorCol = 1;
            _activeSymbolName = string.Empty;
            _breadcrumbPlainText = string.Empty;
            _badgeKind = StatusBadgeKind.Ready;
            _badgeLabel = "READY";

            _openTabs = new List<OpenEditorTab>();
            _discoveredEdkModules = new List<EdkModuleRowInfo>();
            _recentFiles = new List<string>();
            _toolbarButtons = new List<Button>();
            _edkHeaderTexts = new List<TextBlock>();

            _flatButtonStyle = CreateFlatButtonStyle(4.0);
            _pillButtonStyle = CreateFlatButtonStyle(10.0);
            _editorTabButtonStyle = CreateFlatButtonStyle(0.0);
            _dockTabItemStyle = CreateFlatTabItemStyle();
            _overlayEditorStyle = CreateOverlayEditorStyle();

            Title = "ERA UDE — Unified Development Environment (v0.3.0)";
            Width = 1360;
            Height = 860;
            MinWidth = 960;
            MinHeight = 620;
            FontFamily = new FontFamily("Segoe UI");

            ImageSource windowIcon = ProjectTreeHelper.TryLoadWindowIcon(_workspaceRoot);
            if (windowIcon != null)
            {
                Icon = windowIcon;
            }

            _menuBarBorder = new Border();
            _mainMenu = new Menu();
            _fileMenuItem = new MenuItem();
            _newFromTemplateMenuItem = new MenuItem();
            _recentFilesMenuItem = new MenuItem();
            _editMenuItem = new MenuItem();
            _samplesMenuItem = new MenuItem();
            _buildRunMenuItem = new MenuItem();
            _viewMenuItem = new MenuItem();
            _syntaxThemeMenuItem = new MenuItem();

            _topBar = new Border();
            _brandTitle = new TextBlock();
            _versionPill = new Border();
            _versionPillText = new TextBlock();
            _toolbarSeparator = new Border();
            _runButton = new Button();

            _themeBoxBorder = new Border();
            _themeLabel = new TextBlock();
            _syntaxThemeCombo = new ComboBox();
            _modeSwitchBorder = new Border();
            _darkModeBtn = new Button();
            _lightModeBtn = new Button();
            _badgeBorder = new Border();
            _badgeText = new TextBlock();

            _leftGrid = new Grid();
            _explorerHeader = new Border();
            _explorerHeaderText = new TextBlock();
            _fileTree = new TreeView();
            _outlineHeader = new Border();
            _outlineHeaderText = new TextBlock();
            _outlineList = new ListBox();
            _vSplit = new GridSplitter();
            _hSplit = new GridSplitter();

            _tabStripBar = new Border();
            _openTabsPanel = new StackPanel();
            _fontDecBtn = new Button();
            _fontIncBtn = new Button();
            _wrapToggleBtn = new Button();

            _breadcrumbBar = new Border();
            _breadcrumbPanel = new StackPanel();

            _syntaxLegendBar = new Border();
            _legendTitleText = new TextBlock();
            _legendKwText = new TextBlock();
            _legendTypeText = new TextBlock();
            _legendStrText = new TextBlock();
            _legendNumText = new TextBlock();
            _legendFnText = new TextBlock();
            _legendCmtText = new TextBlock();
            _legendOpText = new TextBlock();

            _editorContainer = new Grid();
            _gutterBorder = new Border();
            _editorBackdropBorder = new Border();
            _editorStageGrid = new Grid();
            _activeLineCanvas = new Canvas();
            _activeLineBand = new Border();
            _highlightScroll = new ScrollViewer();
            _highlightBlock = new TextBlock();
            _editor = new TextBox();
            _lineNumbers = new TextBlock();
            _lineNumberScroll = new ScrollViewer();

            _dockBorder = new Border();
            _dockGrid = new Grid();
            _clearConsoleBtn = new Button();
            _bottomTabs = new TabControl();
            _consoleTab = new TabItem();
            _diagnosticsTab = new TabItem();
            _bytecodeTab = new TabItem();
            _edkModulesTab = new TabItem();
            _consoleBox = new TextBox();
            _diagnosticsList = new ListBox();
            _bytecodeBox = new TextBox();
            _edkModulesContainer = new Grid();
            _edkHeaderBorder = new Border();
            _edkModulesList = new ListBox();

            _statusBar = new Border();
            _statusText = new TextBlock();
            _cursorText = new TextBlock();

            _analyzeTimer = new DispatcherTimer();
            _analyzeTimer.Interval = TimeSpan.FromMilliseconds(250);
            _analyzeTimer.Tick += OnAnalyzeTimerTick;

            BuildLayout();
            BindEvents();
            ApplyTheme();
            RefreshWorkspaceTree();
            LoadSampleSnippet();
        }

        public IList<string> GetDiscoveredEdkModuleNames()
        {
            var names = new List<string>(_discoveredEdkModules.Count);
            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                names.Add(_discoveredEdkModules[i].ModuleName);
            }
            return names;
        }

        public void SetColorMode(UiColorMode mode)
        {
            _colorMode = mode;
            _syntaxTheme = ThemeManager.ResolveAutoSyntaxTheme(mode, _syntaxTheme);
            SyncThemeComboSelection();
            ApplyTheme();
        }

        public void SetSyntaxTheme(SyntaxThemeKind theme)
        {
            _syntaxTheme = theme;
            SyncThemeComboSelection();
            ApplyTheme();
        }

        public void IncreaseFontSize()
        {
            SetEditorFontSize(_editorFontSize + 1.0);
        }

        public void DecreaseFontSize()
        {
            SetEditorFontSize(_editorFontSize - 1.0);
        }

        public void SetEditorFontSize(double fontSize)
        {
            _editorFontSize = EditorHelper.ClampFontSize(fontSize);
            _editor.FontSize = _editorFontSize;
            _highlightBlock.FontSize = _editorFontSize;
            _lineNumbers.FontSize = _editorFontSize;
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
        }

        public void ToggleWordWrap()
        {
            SetWordWrap(!_wordWrapEnabled);
        }

        public void SetWordWrap(bool enabled)
        {
            _wordWrapEnabled = enabled;
            _editor.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
            _editor.HorizontalScrollBarVisibility = enabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            _highlightBlock.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
            if (!enabled)
            {
                _highlightBlock.Width = double.NaN;
            }
            else if (_editorScroll != null && _editorScroll.ViewportWidth > 0)
            {
                _highlightBlock.Width = _editorScroll.ViewportWidth;
            }
            _wrapToggleBtn.Content = enabled ? "Wrap: On" : "Wrap: Off";
            ApplyWrapButtonTheme(ThemeManager.GetUiPalette(_colorMode));
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
        }

        public void OpenFileInEditor(string path, bool isReadOnly)
        {
            LoadFile(path, isReadOnly);
        }

        public void SelectDockTab(int index)
        {
            if (index >= 0 && index < _bottomTabs.Items.Count)
            {
                _bottomTabs.SelectedIndex = index;
                UpdateDockTabStyles();
            }
        }

        public void SetWorkspaceFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath))
            {
                return;
            }
            string fullDir = System.IO.Path.GetFullPath(folderPath);
            if (!Directory.Exists(fullDir))
            {
                return;
            }
            _workspaceRoot = fullDir;
            RefreshWorkspaceTree();
            RebuildBreadcrumbUi();
            _statusText.Text = "Workspace: " + _workspaceRoot + " \u2022 EDK 0.3.0";
        }

        public bool SaveFileToPath(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath))
            {
                return false;
            }

            try
            {
                string fullPath = System.IO.Path.GetFullPath(targetPath);
                string dir = System.IO.Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string content = _editor.Text ?? string.Empty;
                File.WriteAllText(fullPath, content, new UTF8Encoding(false));

                _currentFilePath = fullPath;
                _isReadOnlyFile = false;
                _isDirty = false;
                _editor.IsReadOnly = false;

                if (_activeTab != null)
                {
                    _activeTab.Key = fullPath;
                    _activeTab.FilePath = fullPath;
                    _activeTab.Title = System.IO.Path.GetFileName(fullPath);
                    _activeTab.Content = content;
                    _activeTab.IsDirty = false;
                    _activeTab.IsReadOnly = false;
                }

                RecordRecentFilePath(fullPath);
                UpdateFileHeader();
                RefreshWorkspaceTree();
                RunAnalyze();
                _statusText.Text = "Saved " + fullPath;
                return true;
            }
            catch (Exception ex)
            {
                _statusText.Text = "Save error: " + ex.Message;
                return false;
            }
        }

        public void CreateNewUntitledFile()
        {
            _untitledCounter++;
            string title = string.Format(CultureInfo.InvariantCulture, "<untitled-{0}.era>", _untitledCounter);
            string key = "untitled://" + _untitledCounter.ToString(CultureInfo.InvariantCulture);
            StarterTemplate blank = EnterpriseTemplates.FindById("blank");
            string code = blank != null
                ? blank.Code
                : "// New ERA source file\r\nfunction main {\r\n    print 0;\r\n}\r\n";
            OpenOrActivateTab(key, null, title, code, false, true);
            _statusText.Text = "Created " + title;
        }

        public bool LoadTemplateById(string templateId)
        {
            if (string.IsNullOrEmpty(templateId))
            {
                return false;
            }
            StarterTemplate tmpl = EnterpriseTemplates.FindById(templateId);
            if (tmpl == null)
            {
                return false;
            }
            string title = string.IsNullOrEmpty(tmpl.SuggestedFileName) ? (tmpl.Id + ".era") : tmpl.SuggestedFileName;
            string key = "template://" + tmpl.Id;
            OpenOrActivateTab(key, null, title, tmpl.Code, false, true);
            _statusText.Text = "Loaded template: " + tmpl.DisplayName + " (" + title + ")";
            return true;
        }

        public void ClearConsole()
        {
            _consoleBox.Clear();
            _statusText.Text = "Console cleared";
        }

        public void RunProgram()
        {
            RunCurrentProgram();
        }

        public void ApplyTheme()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            Background = ui.Chrome;
            Foreground = ui.Text;

            // Enterprise Top Menu Bar
            _menuBarBorder.Background = ui.Chrome;
            _menuBarBorder.BorderBrush = ui.Border;
            _mainMenu.Style = ThemeManager.CreateTopMenuStyle(ui);
            _mainMenu.Background = ui.Chrome;
            _mainMenu.Foreground = ui.Text;
            ApplyControlSelectionColors(_mainMenu, ui);
            ApplyMenuTreeStyles(_mainMenu.Items, ui);

            // Top Toolbar
            _topBar.Background = ui.Panel;
            _topBar.BorderBrush = ui.Border;
            _brandTitle.Foreground = ui.Text;
            _versionPill.Background = ui.AccentSoft;
            _versionPillText.Foreground = ui.Accent;
            _toolbarSeparator.Background = ui.Border;

            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                Button btn = _toolbarButtons[i];
                btn.Background = ui.Editor;
                btn.Foreground = ui.Text;
                btn.BorderBrush = ui.Border;
            }

            _runButton.Background = ui.Accent;
            _runButton.Foreground = ui.AccentFg;
            _runButton.BorderBrush = ui.Accent;

            // Theme selector & mode toggle pill
            _themeBoxBorder.Background = ui.Chrome;
            _themeBoxBorder.BorderBrush = ui.Border;
            _themeLabel.Foreground = ui.Muted;

            _syntaxThemeCombo.Style = ThemeManager.CreateComboBoxStyle(ui);
            Style comboItemStyle = ThemeManager.CreateComboBoxItemStyle(ui);
            _syntaxThemeCombo.ItemContainerStyle = comboItemStyle;
            _syntaxThemeCombo.Background = ui.Chrome;
            _syntaxThemeCombo.Foreground = ui.Text;
            _syntaxThemeCombo.BorderBrush = ui.Border;
            ApplyControlSelectionColors(_syntaxThemeCombo, ui);
            for (int i = 0; i < _syntaxThemeCombo.Items.Count; i++)
            {
                var cbi = _syntaxThemeCombo.Items[i] as ComboBoxItem;
                if (cbi != null)
                {
                    cbi.ClearValue(Control.BackgroundProperty);
                    cbi.ClearValue(Control.ForegroundProperty);
                    cbi.Style = comboItemStyle;
                }
            }

            _modeSwitchBorder.Background = ui.Chrome;
            _modeSwitchBorder.BorderBrush = ui.Border;
            if (_colorMode == UiColorMode.Dark)
            {
                _darkModeBtn.Background = ui.AccentSoft;
                _darkModeBtn.Foreground = ui.Accent;
                _darkModeBtn.BorderBrush = Brushes.Transparent;
                _lightModeBtn.Background = Brushes.Transparent;
                _lightModeBtn.Foreground = ui.Muted;
                _lightModeBtn.BorderBrush = Brushes.Transparent;
            }
            else
            {
                _lightModeBtn.Background = ui.AccentSoft;
                _lightModeBtn.Foreground = ui.Accent;
                _lightModeBtn.BorderBrush = Brushes.Transparent;
                _darkModeBtn.Background = Brushes.Transparent;
                _darkModeBtn.Foreground = ui.Muted;
                _darkModeBtn.BorderBrush = Brushes.Transparent;
            }

            ApplyBadgeTheme(ui);

            // Left Sidebar
            _leftGrid.Background = ui.Panel;
            _explorerHeader.Background = ui.Chrome;
            _explorerHeader.BorderBrush = ui.Border;
            _explorerHeaderText.Foreground = ui.Muted;

            ApplyControlSelectionColors(_fileTree, ui);
            ProjectTreeHelper.ApplyTreeTheme(_fileTree, ui);

            _outlineHeader.Background = ui.Chrome;
            _outlineHeader.BorderBrush = ui.Border;
            _outlineHeaderText.Foreground = ui.Muted;

            _outlineList.Background = ui.Panel;
            _outlineList.Foreground = syn.Type;
            ApplyControlSelectionColors(_outlineList, ui);
            for (int i = 0; i < _outlineList.Items.Count; i++)
            {
                var item = _outlineList.Items[i] as ListBoxItem;
                if (item != null)
                {
                    item.Foreground = syn.Function;
                }
            }

            _vSplit.Background = ui.Border;
            _hSplit.Background = ui.Border;

            // Open File Tab Strip + Editor Controls
            _tabStripBar.Background = ui.Panel;
            _tabStripBar.BorderBrush = ui.Border;
            _fontDecBtn.Background = ui.Chrome;
            _fontDecBtn.Foreground = ui.Muted;
            _fontDecBtn.BorderBrush = ui.Border;
            _fontIncBtn.Background = ui.Chrome;
            _fontIncBtn.Foreground = ui.Muted;
            _fontIncBtn.BorderBrush = ui.Border;
            ApplyWrapButtonTheme(ui);
            RebuildOpenTabsUi();

            // Breadcrumb Strip
            _breadcrumbBar.Background = ui.Editor;
            _breadcrumbBar.BorderBrush = ui.Border;
            RebuildBreadcrumbUi();

            // Syntax Color Legend Strip
            _syntaxLegendBar.Background = ui.Panel;
            _syntaxLegendBar.BorderBrush = ui.Border;
            _legendTitleText.Text = "Syntax (" + syn.DisplayName + "):";
            _legendTitleText.Foreground = ui.Muted;
            _legendKwText.Foreground = syn.Keyword;
            _legendTypeText.Foreground = syn.Type;
            _legendStrText.Foreground = syn.String;
            _legendNumText.Foreground = syn.Number;
            _legendFnText.Foreground = syn.Function;
            _legendCmtText.Foreground = syn.Comment;
            _legendOpText.Foreground = syn.Operator;

            // Editor, Active Line Band, Syntax Overlay & Gutter
            _editorContainer.Background = ui.Editor;
            _editorBackdropBorder.Background = ui.Editor;
            _gutterBorder.Background = ui.Panel;
            _gutterBorder.BorderBrush = ui.Border;
            _lineNumberScroll.Background = ui.Panel;
            _lineNumbers.Foreground = ui.Muted;

            _activeLineBand.Background = ui.ActiveLine;
            _activeLineBand.BorderBrush = ui.Accent;

            _editor.Background = Brushes.Transparent;
            _editor.Foreground = Brushes.Transparent;
            _editor.CaretBrush = ui.Accent;
            _editor.SelectionBrush = ui.Accent;
            _editor.SelectionOpacity = 0.28;

            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();

            // Bottom Dock
            _dockBorder.Background = ui.Panel;
            _dockBorder.BorderBrush = ui.Border;
            _bottomTabs.Style = CreateDockTabControlStyle(ui);
            _bottomTabs.Background = ui.Panel;
            _bottomTabs.BorderBrush = ui.Border;
            _clearConsoleBtn.Background = ui.Chrome;
            _clearConsoleBtn.Foreground = ui.Muted;
            _clearConsoleBtn.BorderBrush = ui.Border;
            UpdateDockTabStyles();

            _consoleBox.Background = ui.Editor;
            _consoleBox.Foreground = ui.Text;
            _consoleBox.CaretBrush = ui.Accent;

            _diagnosticsList.Background = ui.Editor;
            _diagnosticsList.Foreground = ui.Error;
            ApplyControlSelectionColors(_diagnosticsList, ui);
            for (int i = 0; i < _diagnosticsList.Items.Count; i++)
            {
                var item = _diagnosticsList.Items[i] as ListBoxItem;
                if (item != null)
                {
                    item.Foreground = ui.Error;
                }
            }

            _bytecodeBox.Background = ui.Editor;
            _bytecodeBox.Foreground = syn.Operator;
            _bytecodeBox.CaretBrush = ui.Accent;

            _edkModulesContainer.Background = ui.Editor;
            _edkHeaderBorder.Background = ui.Panel;
            _edkHeaderBorder.BorderBrush = ui.Border;
            for (int i = 0; i < _edkHeaderTexts.Count; i++)
            {
                _edkHeaderTexts[i].Foreground = ui.Muted;
            }
            _edkModulesList.Background = ui.Editor;
            _edkModulesList.Foreground = ui.Text;
            ApplyControlSelectionColors(_edkModulesList, ui);
            RebuildEdkModulesUi();

            // Status Bar
            _statusBar.Background = ui.Panel;
            _statusBar.BorderBrush = ui.Border;
            _statusText.Foreground = ui.Muted;
            _cursorText.Foreground = ui.Muted;
            UpdateStatusBarRight();
        }

        private void BuildLayout()
        {
            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Enterprise Top Menu
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: 48px Stitch Toolbar
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Row 2: Main Split
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 3: Status Bar

            // 0. Enterprise Standard Top Menu Bar
            BuildMainMenuBar();
            _menuBarBorder.BorderThickness = new Thickness(0);
            _menuBarBorder.Padding = new Thickness(0);
            _menuBarBorder.Child = _mainMenu;
            Grid.SetRow(_menuBarBorder, 0);
            rootGrid.Children.Add(_menuBarBorder);

            // 1. Top Application Toolbar
            _topBar.MinHeight = 48;
            _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _topBar.Padding = new Thickness(12, 7, 12, 7);

            var topDock = new DockPanel();
            topDock.LastChildFill = false;

            // Left Brand: Logo + ERA UDE + v0.3.0 Pill
            var brandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            ImageSource brandLogo = ProjectTreeHelper.TryLoadIconWithFallback(_workspaceRoot, "era-logo-32.png", "era-logo-16.png");
            if (brandLogo != null)
            {
                brandRow.Children.Add(new Image
                {
                    Source = brandLogo,
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            _brandTitle.Text = "ERA UDE";
            _brandTitle.FontWeight = FontWeights.Bold;
            _brandTitle.FontSize = 15;
            _brandTitle.VerticalAlignment = VerticalAlignment.Center;
            _brandTitle.Margin = new Thickness(0, 0, 8, 0);
            brandRow.Children.Add(_brandTitle);

            _versionPill.CornerRadius = new CornerRadius(10);
            _versionPill.Padding = new Thickness(7, 2, 7, 2);
            _versionPill.VerticalAlignment = VerticalAlignment.Center;
            _versionPillText.Text = "v0.3.0";
            _versionPillText.FontFamily = new FontFamily("Consolas");
            _versionPillText.FontSize = 11;
            _versionPillText.FontWeight = FontWeights.SemiBold;
            _versionPill.Child = _versionPillText;
            brandRow.Children.Add(_versionPill);

            DockPanel.SetDock(brandRow, Dock.Left);
            topDock.Children.Add(brandRow);

            // Center Actions (Enterprise Split-Dropdown & Direct Action Buttons)
            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Button newDropBtn = AddToolbarButton(buttonPanel, "New \u25BE", null);
            newDropBtn.Click += delegate { OpenToolbarDropdown(newDropBtn, BuildNewDropdownMenu()); };

            Button sampleDropBtn = AddToolbarButton(buttonPanel, "Sample \u25BE", null);
            sampleDropBtn.Click += delegate { OpenToolbarDropdown(sampleDropBtn, BuildSampleDropdownMenu()); };

            Button openDropBtn = AddToolbarButton(buttonPanel, "Open \u25BE", null);
            openDropBtn.Click += delegate { OpenToolbarDropdown(openDropBtn, BuildOpenDropdownMenu()); };

            Button saveDropBtn = AddToolbarButton(buttonPanel, "Save \u25BE", null);
            saveDropBtn.Click += delegate { OpenToolbarDropdown(saveDropBtn, BuildSaveDropdownMenu()); };

            AddToolbarButton(buttonPanel, "Refresh Tree", delegate { RefreshWorkspaceTree(); });

            _toolbarSeparator.Width = 1;
            _toolbarSeparator.Height = 18;
            _toolbarSeparator.Margin = new Thickness(4, 0, 8, 0);
            _toolbarSeparator.VerticalAlignment = VerticalAlignment.Center;
            buttonPanel.Children.Add(_toolbarSeparator);

            AddToolbarButton(buttonPanel, "Check (F7)", delegate { RunAnalyze(); });
            AddToolbarButton(buttonPanel, "Build .erab (Ctrl+B)", delegate { BuildCurrentErab(); });

            _runButton.Content = "Run (F5)";
            _runButton.Style = _flatButtonStyle;
            _runButton.FontWeight = FontWeights.SemiBold;
            _runButton.FontSize = 12;
            _runButton.Margin = new Thickness(0, 0, 6, 0);
            _runButton.Padding = new Thickness(11, 4, 11, 4);
            _runButton.BorderThickness = new Thickness(1);
            _runButton.Cursor = Cursors.Hand;
            _runButton.Click += delegate { RunCurrentProgram(); };
            buttonPanel.Children.Add(_runButton);

            DockPanel.SetDock(buttonPanel, Dock.Left);
            topDock.Children.Add(buttonPanel);

            // Right Controls: Theme Dropdown + Dark/Light Toggle + Status Badge Pill
            var rightControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _themeBoxBorder.CornerRadius = new CornerRadius(5);
            _themeBoxBorder.BorderThickness = new Thickness(1);
            _themeBoxBorder.Padding = new Thickness(7, 2, 4, 2);
            _themeBoxBorder.Margin = new Thickness(0, 0, 8, 0);
            var themeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _themeLabel.Text = "Theme:";
            _themeLabel.FontSize = 11.5;
            _themeLabel.VerticalAlignment = VerticalAlignment.Center;
            _themeLabel.Margin = new Thickness(0, 0, 5, 0);
            themeRow.Children.Add(_themeLabel);

            _syntaxThemeCombo.Width = 126;
            _syntaxThemeCombo.FontSize = 11.5;
            _syntaxThemeCombo.BorderThickness = new Thickness(0);
            _syntaxThemeCombo.VerticalAlignment = VerticalAlignment.Center;
            SyntaxThemeKind[] allThemes = ThemeManager.GetAllSyntaxThemes();
            for (int i = 0; i < allThemes.Length; i++)
            {
                var cbi = new ComboBoxItem
                {
                    Content = ThemeManager.GetDisplayName(allThemes[i]),
                    Tag = allThemes[i]
                };
                _syntaxThemeCombo.Items.Add(cbi);
            }
            _syntaxThemeCombo.SelectedIndex = 0;
            themeRow.Children.Add(_syntaxThemeCombo);
            _themeBoxBorder.Child = themeRow;
            rightControls.Children.Add(_themeBoxBorder);

            // Dark / Light Switch Pill
            _modeSwitchBorder.CornerRadius = new CornerRadius(12);
            _modeSwitchBorder.BorderThickness = new Thickness(1);
            _modeSwitchBorder.Padding = new Thickness(2);
            _modeSwitchBorder.Margin = new Thickness(0, 0, 8, 0);
            var modeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _darkModeBtn.Content = "Dark";
            _darkModeBtn.Style = _pillButtonStyle;
            _darkModeBtn.FontSize = 11.5;
            _darkModeBtn.FontWeight = FontWeights.SemiBold;
            _darkModeBtn.Padding = new Thickness(9, 2, 9, 2);
            _darkModeBtn.BorderThickness = new Thickness(0);
            _darkModeBtn.Cursor = Cursors.Hand;
            _darkModeBtn.Click += delegate { SetColorMode(UiColorMode.Dark); };

            _lightModeBtn.Content = "Light";
            _lightModeBtn.Style = _pillButtonStyle;
            _lightModeBtn.FontSize = 11.5;
            _lightModeBtn.FontWeight = FontWeights.SemiBold;
            _lightModeBtn.Padding = new Thickness(9, 2, 9, 2);
            _lightModeBtn.BorderThickness = new Thickness(0);
            _lightModeBtn.Cursor = Cursors.Hand;
            _lightModeBtn.Click += delegate { SetColorMode(UiColorMode.Light); };

            modeRow.Children.Add(_darkModeBtn);
            modeRow.Children.Add(_lightModeBtn);
            _modeSwitchBorder.Child = modeRow;
            rightControls.Children.Add(_modeSwitchBorder);

            // Status Badge Pill
            _badgeBorder.CornerRadius = new CornerRadius(11);
            _badgeBorder.Padding = new Thickness(10, 3, 10, 3);
            _badgeBorder.VerticalAlignment = VerticalAlignment.Center;
            _badgeText.Text = "READY";
            _badgeText.FontFamily = new FontFamily("Consolas");
            _badgeText.FontSize = 11.5;
            _badgeText.FontWeight = FontWeights.SemiBold;
            _badgeText.VerticalAlignment = VerticalAlignment.Center;
            _badgeBorder.Child = _badgeText;
            rightControls.Children.Add(_badgeBorder);

            DockPanel.SetDock(rightControls, Dock.Right);
            topDock.Children.Add(rightControls);

            _topBar.Child = topDock;
            Grid.SetRow(_topBar, 1);
            rootGrid.Children.Add(_topBar);

            // 2. Main Split Area
            var mainGrid = new Grid();
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(276), MinWidth = 210 });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Sidebar (Explorer + Functions Outline)
            _leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            _leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            ConfigureSectionHeader(_explorerHeader, _explorerHeaderText, "PROJECT & EDK EXPLORER");
            Grid.SetRow(_explorerHeader, 0);
            _leftGrid.Children.Add(_explorerHeader);

            _fileTree.BorderThickness = new Thickness(0);
            _fileTree.Padding = new Thickness(4);
            Grid.SetRow(_fileTree, 1);
            _leftGrid.Children.Add(_fileTree);

            ConfigureSectionHeader(_outlineHeader, _outlineHeaderText, "FUNCTIONS OUTLINE");
            Grid.SetRow(_outlineHeader, 2);
            _leftGrid.Children.Add(_outlineHeader);

            _outlineList.BorderThickness = new Thickness(0);
            _outlineList.FontFamily = new FontFamily("Consolas");
            _outlineList.FontSize = 12;
            _outlineList.Padding = new Thickness(4);
            Grid.SetRow(_outlineList, 3);
            _leftGrid.Children.Add(_outlineList);

            Grid.SetColumn(_leftGrid, 0);
            mainGrid.Children.Add(_leftGrid);

            _vSplit.Width = 4;
            _vSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_vSplit, 1);
            mainGrid.Children.Add(_vSplit);

            // 3. Right Content (Tab Strip + Breadcrumb + Legend + Editor + Bottom Inspector Dock)
            var rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Open File Tab Strip
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Breadcrumb Strip
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Syntax Color Legend
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) }); // Editor
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(4) }); // Splitter
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220), MinHeight = 160 }); // Dock

            // Open File Tab Strip + A- / A+ / Wrap Controls
            _tabStripBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _tabStripBar.Padding = new Thickness(6, 0, 8, 0);
            var tabStripDock = new DockPanel();

            var editorControlsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 4, 0, 4)
            };

            ConfigureMiniControlButton(_fontDecBtn, "A-", delegate { DecreaseFontSize(); });
            ConfigureMiniControlButton(_fontIncBtn, "A+", delegate { IncreaseFontSize(); });
            ConfigureMiniControlButton(_wrapToggleBtn, "Wrap: Off", delegate { ToggleWordWrap(); });
            editorControlsPanel.Children.Add(_fontDecBtn);
            editorControlsPanel.Children.Add(_fontIncBtn);
            editorControlsPanel.Children.Add(_wrapToggleBtn);

            DockPanel.SetDock(editorControlsPanel, Dock.Right);
            tabStripDock.Children.Add(editorControlsPanel);

            var tabsScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _openTabsPanel.Orientation = Orientation.Horizontal;
            _openTabsPanel.VerticalAlignment = VerticalAlignment.Stretch;
            tabsScroll.Content = _openTabsPanel;
            tabStripDock.Children.Add(tabsScroll);

            _tabStripBar.Child = tabStripDock;
            Grid.SetRow(_tabStripBar, 0);
            rightGrid.Children.Add(_tabStripBar);

            // Breadcrumb Strip
            _breadcrumbBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _breadcrumbBar.Padding = new Thickness(12, 4, 12, 4);
            _breadcrumbPanel.Orientation = Orientation.Horizontal;
            _breadcrumbPanel.VerticalAlignment = VerticalAlignment.Center;
            _breadcrumbBar.Child = _breadcrumbPanel;
            Grid.SetRow(_breadcrumbBar, 1);
            rightGrid.Children.Add(_breadcrumbBar);

            // Syntax Color Legend Strip
            _syntaxLegendBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _syntaxLegendBar.Padding = new Thickness(12, 3, 12, 3);
            var legendPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            ConfigureLegendToken(_legendTitleText, "Syntax (ERA Neon):", FontWeights.Normal, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendKwText, "keyword", FontWeights.SemiBold, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendTypeText, "Type", FontWeights.Normal, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendStrText, "\"string\"", FontWeights.Normal, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendNumText, "42", FontWeights.Normal, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendFnText, "function()", FontWeights.Normal, FontStyles.Normal, 10);
            ConfigureLegendToken(_legendCmtText, "// comment", FontWeights.Normal, FontStyles.Italic, 10);
            ConfigureLegendToken(_legendOpText, "-> ==", FontWeights.Normal, FontStyles.Normal, 0);

            legendPanel.Children.Add(_legendTitleText);
            legendPanel.Children.Add(_legendKwText);
            legendPanel.Children.Add(_legendTypeText);
            legendPanel.Children.Add(_legendStrText);
            legendPanel.Children.Add(_legendNumText);
            legendPanel.Children.Add(_legendFnText);
            legendPanel.Children.Add(_legendCmtText);
            legendPanel.Children.Add(_legendOpText);

            _syntaxLegendBar.Child = legendPanel;
            Grid.SetRow(_syntaxLegendBar, 2);
            rightGrid.Children.Add(_syntaxLegendBar);

            // Editor + Line Gutter + Live Syntax Highlighting Overlay + Active Line Band
            _editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            _editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _lineNumbers.FontFamily = new FontFamily("Consolas");
            _lineNumbers.FontSize = _editorFontSize;
            _lineNumbers.TextAlignment = TextAlignment.Right;
            _lineNumbers.Padding = new Thickness(6, 10, 10, 10);
            _lineNumbers.Text = "1";
            TextOptions.SetTextFormattingMode(_lineNumbers, TextFormattingMode.Display);

            _lineNumberScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.Content = _lineNumbers;

            _gutterBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            _gutterBorder.Child = _lineNumberScroll;
            Grid.SetColumn(_gutterBorder, 0);
            _editorContainer.Children.Add(_gutterBorder);

            // Layer 1 (Bottom): Active-line highlight band canvas
            _activeLineCanvas.ClipToBounds = true;
            _activeLineCanvas.IsHitTestVisible = false;
            _activeLineBand.BorderThickness = new Thickness(2, 0, 0, 0);
            _activeLineBand.IsHitTestVisible = false;
            _activeLineBand.Height = _editorFontSize + 4.0;
            Canvas.SetLeft(_activeLineBand, 0.0);
            Canvas.SetTop(_activeLineBand, 10.0);
            _activeLineCanvas.Children.Add(_activeLineBand);
            _editorStageGrid.Children.Add(_activeLineCanvas);

            // Layer 2 (Middle): Non-hit-testable syntax-highlighted TextBlock overlay
            _highlightBlock.FontFamily = new FontFamily("Consolas");
            _highlightBlock.FontSize = _editorFontSize;
            _highlightBlock.Padding = new Thickness(10);
            _highlightBlock.Margin = new Thickness(2, 0, 2, 0);
            _highlightBlock.TextWrapping = TextWrapping.NoWrap;
            _highlightBlock.Background = Brushes.Transparent;
            _highlightBlock.IsHitTestVisible = false;
            TextOptions.SetTextFormattingMode(_highlightBlock, TextFormattingMode.Display);

            _highlightScroll.IsHitTestVisible = false;
            _highlightScroll.Focusable = false;
            _highlightScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _highlightScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _highlightScroll.Background = Brushes.Transparent;
            _highlightScroll.BorderThickness = new Thickness(0);
            _highlightScroll.Padding = new Thickness(0);
            _highlightScroll.Content = _highlightBlock;
            _editorStageGrid.Children.Add(_highlightScroll);

            // Layer 3 (Top): Transparent native TextBox for editing, selection, caret, undo/redo, IME, and scrolling
            _editor.Style = _overlayEditorStyle;
            _editor.BorderThickness = new Thickness(0);
            _editor.FontFamily = new FontFamily("Consolas");
            _editor.FontSize = _editorFontSize;
            _editor.AcceptsReturn = true;
            _editor.AcceptsTab = true;
            _editor.TextWrapping = TextWrapping.NoWrap;
            _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.Padding = new Thickness(10);
            _editor.Background = Brushes.Transparent;
            _editor.Foreground = Brushes.Transparent;
            _editor.SelectionOpacity = 0.28;
            TextOptions.SetTextFormattingMode(_editor, TextFormattingMode.Display);
            _editorStageGrid.Children.Add(_editor);

            _editorBackdropBorder.BorderThickness = new Thickness(0);
            _editorBackdropBorder.Child = _editorStageGrid;
            Grid.SetColumn(_editorBackdropBorder, 1);
            _editorContainer.Children.Add(_editorBackdropBorder);

            Grid.SetRow(_editorContainer, 3);
            rightGrid.Children.Add(_editorContainer);

            _hSplit.Height = 4;
            _hSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(_hSplit, 4);
            rightGrid.Children.Add(_hSplit);

            // 4. Bottom Inspector Dock (4 Tabs: Output Console, Diagnostics, .erab Bytecode, EDK Modules)
            _dockBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            _bottomTabs.BorderThickness = new Thickness(0);
            _bottomTabs.Padding = new Thickness(0);

            ConfigureReadOnlyTextBox(_consoleBox);
            ConfigureReadOnlyTextBox(_bytecodeBox);

            _diagnosticsList.BorderThickness = new Thickness(0);
            _diagnosticsList.FontFamily = new FontFamily("Consolas");
            _diagnosticsList.FontSize = 12;
            _diagnosticsList.Padding = new Thickness(6);

            BuildEdkModulesPanel();

            ConfigureDockTab(_consoleTab, "Output Console", _consoleBox);
            ConfigureDockTab(_diagnosticsTab, "Diagnostics (0)", _diagnosticsList);
            ConfigureDockTab(_bytecodeTab, ".erab Bytecode", _bytecodeBox);
            ConfigureDockTab(_edkModulesTab, "EDK Modules", _edkModulesContainer);

            _bottomTabs.Items.Add(_consoleTab);
            _bottomTabs.Items.Add(_diagnosticsTab);
            _bottomTabs.Items.Add(_bytecodeTab);
            _bottomTabs.Items.Add(_edkModulesTab);
            _bottomTabs.SelectedIndex = 0;

            ConfigureMiniControlButton(_clearConsoleBtn, "Clear Console", delegate { ClearConsole(); });
            _clearConsoleBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _clearConsoleBtn.VerticalAlignment = VerticalAlignment.Top;
            _clearConsoleBtn.Margin = new Thickness(0, 4, 10, 0);
            Panel.SetZIndex(_clearConsoleBtn, 2);

            _dockGrid.Children.Add(_bottomTabs);
            _dockGrid.Children.Add(_clearConsoleBtn);

            _dockBorder.Child = _dockGrid;
            Grid.SetRow(_dockBorder, 5);
            rightGrid.Children.Add(_dockBorder);

            Grid.SetColumn(rightGrid, 2);
            mainGrid.Children.Add(rightGrid);

            Grid.SetRow(mainGrid, 2);
            rootGrid.Children.Add(mainGrid);

            // 5. Bottom IDE Status Bar
            _statusBar.BorderThickness = new Thickness(0, 1, 0, 0);
            _statusBar.Padding = new Thickness(12, 4, 12, 4);
            var statusDock = new DockPanel();

            _statusText.Text = "Workspace: " + _workspaceRoot + " \u2022 EDK 0.3.0";
            _statusText.FontFamily = new FontFamily("Consolas");
            _statusText.FontSize = 11.5;
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_statusText, Dock.Left);
            statusDock.Children.Add(_statusText);

            _cursorText.FontFamily = new FontFamily("Consolas");
            _cursorText.FontSize = 11.5;
            _cursorText.VerticalAlignment = VerticalAlignment.Center;
            _cursorText.HorizontalAlignment = HorizontalAlignment.Right;
            statusDock.Children.Add(_cursorText);

            _statusBar.Child = statusDock;
            Grid.SetRow(_statusBar, 3);
            rootGrid.Children.Add(_statusBar);

            Content = rootGrid;
        }

        private void BuildEdkModulesPanel()
        {
            _edkModulesContainer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _edkModulesContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _edkHeaderBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            _edkHeaderBorder.Padding = new Thickness(10, 5, 10, 5);

            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });

            AddEdkHeaderColumn(headerGrid, 0, "Module");
            AddEdkHeaderColumn(headerGrid, 1, "Version");
            AddEdkHeaderColumn(headerGrid, 2, "Files");
            AddEdkHeaderColumn(headerGrid, 3, "Status");

            _edkHeaderBorder.Child = headerGrid;
            Grid.SetRow(_edkHeaderBorder, 0);
            _edkModulesContainer.Children.Add(_edkHeaderBorder);

            _edkModulesList.BorderThickness = new Thickness(0);
            _edkModulesList.FontFamily = new FontFamily("Consolas");
            _edkModulesList.FontSize = 12;
            _edkModulesList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _edkModulesList.Padding = new Thickness(4);
            Grid.SetRow(_edkModulesList, 1);
            _edkModulesContainer.Children.Add(_edkModulesList);
        }

        private void AddEdkHeaderColumn(Grid headerGrid, int col, string title)
        {
            var tb = new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            Grid.SetColumn(tb, col);
            headerGrid.Children.Add(tb);
            _edkHeaderTexts.Add(tb);
        }

        private void BindEvents()
        {
            _editor.TextChanged += OnEditorTextChanged;
            _editor.SelectionChanged += OnEditorSelectionChanged;
            _editorStageGrid.SizeChanged += delegate { UpdateActiveLineBand(); };
            _editor.Loaded += delegate
            {
                _editorScroll = FindVisualChild<ScrollViewer>(_editor);
                if (_editorScroll != null)
                {
                    _editorScroll.ScrollChanged += delegate(object s, ScrollChangedEventArgs e)
                    {
                        _lineNumberScroll.ScrollToVerticalOffset(e.VerticalOffset);
                        _highlightScroll.ScrollToVerticalOffset(e.VerticalOffset);
                        _highlightScroll.ScrollToHorizontalOffset(e.HorizontalOffset);
                        if (_wordWrapEnabled && e.ViewportWidth > 0)
                        {
                            _highlightBlock.Width = e.ViewportWidth;
                        }
                        UpdateActiveLineBand();
                    };
                }
                UpdateActiveLineBand();
            };

            _syntaxThemeCombo.SelectionChanged += OnSyntaxThemeSelectionChanged;
            _bottomTabs.SelectionChanged += delegate { UpdateDockTabStyles(); };
            _fileTree.SelectedItemChanged += OnFileTreeSelected;
            _outlineList.SelectionChanged += OnOutlineSelected;
            _diagnosticsList.SelectionChanged += OnDiagnosticSelected;
            _edkModulesList.SelectionChanged += OnEdkModuleSelected;
            KeyDown += OnWindowKeyDown;
        }

        private void OnSyntaxThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressThemeEvents)
            {
                return;
            }
            var item = _syntaxThemeCombo.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is SyntaxThemeKind)
            {
                _syntaxTheme = (SyntaxThemeKind)item.Tag;
                ApplyTheme();
            }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys mods = Keyboard.Modifiers;
            bool ctrlOnly = mods == ModifierKeys.Control;
            bool ctrlShift = mods == (ModifierKeys.Control | ModifierKeys.Shift);

            if (e.Key == Key.F5)
            {
                e.Handled = true;
                RunCurrentProgram();
            }
            else if (e.Key == Key.F7)
            {
                e.Handled = true;
                RunAnalyze();
            }
            else if (e.Key == Key.O && ctrlShift)
            {
                e.Handled = true;
                OpenWorkspaceFolderPrompt();
            }
            else if (e.Key == Key.O && ctrlOnly)
            {
                e.Handled = true;
                OpenFileDialogPrompt();
            }
            else if (e.Key == Key.S && ctrlShift)
            {
                e.Handled = true;
                SaveAsPrompt();
            }
            else if (e.Key == Key.S && ctrlOnly)
            {
                e.Handled = true;
                SaveCurrentFile();
            }
            else if (e.Key == Key.N && ctrlOnly)
            {
                e.Handled = true;
                CreateNewUntitledFile();
            }
            else if (e.Key == Key.B && ctrlOnly)
            {
                e.Handled = true;
                BuildCurrentErab();
            }
            else if (e.Key == Key.W && ctrlOnly)
            {
                e.Handled = true;
                CloseActiveTab();
            }
            else if (e.Key == Key.L && ctrlOnly)
            {
                e.Handled = true;
                ClearConsole();
            }
        }

        private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextEvents)
            {
                return;
            }
            _isDirty = true;
            if (_activeTab != null)
            {
                _activeTab.IsDirty = true;
                _activeTab.Content = _editor.Text ?? string.Empty;
            }
            UpdateFileHeader();
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            _analyzeTimer.Stop();
            _analyzeTimer.Start();
        }

        private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
        {
            int line;
            int col;
            EditorHelper.GetLineColumn(_editor.Text, _editor.CaretIndex, out line, out col);
            _lastCursorLine = line;
            _lastCursorCol = col;
            if (_activeTab != null)
            {
                _activeTab.CaretIndex = _editor.CaretIndex;
            }
            UpdateStatusBarRight();
            UpdateActiveLineBand();
        }

        private void OnAnalyzeTimerTick(object sender, EventArgs e)
        {
            _analyzeTimer.Stop();
            RunAnalyze();
        }

        private void OnFileTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            var item = e.NewValue as TreeViewItem;
            if (item == null)
            {
                return;
            }

            var entry = item.Tag as WorkspaceEntry;
            if (entry == null || entry.IsDirectory || !File.Exists(entry.FullPath))
            {
                return;
            }

            if (string.Equals(System.IO.Path.GetExtension(entry.FullPath), ".erab", StringComparison.OrdinalIgnoreCase))
            {
                InspectErabFile(entry.FullPath);
                return;
            }

            LoadFile(entry.FullPath, entry.IsReadOnly);
        }

        private void OnOutlineSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _outlineList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var sym = item.Tag as FunctionSymbolInfo;
            if (sym != null)
            {
                _activeSymbolName = sym.Name + "()";
                RebuildBreadcrumbUi();
                JumpToLocation(sym.Line, sym.Column);
            }
        }

        private void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _diagnosticsList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var diag = item.Tag as UdeDiagnostic;
            if (diag != null)
            {
                JumpToLocation(diag.Line, diag.Column);
            }
        }

        private void OnEdkModuleSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _edkModulesList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var info = item.Tag as EdkModuleRowInfo;
            if (info == null || info.Entry == null || info.Entry.Children.Count == 0)
            {
                return;
            }
            WorkspaceEntry firstFile = info.Entry.Children[0];
            if (!firstFile.IsDirectory && File.Exists(firstFile.FullPath))
            {
                LoadFile(firstFile.FullPath, true);
            }
        }

        private void JumpToLocation(int line, int column)
        {
            int offset = EditorHelper.ComputeCharOffset(_editor.Text, line, column);
            _editor.Focus();
            _editor.CaretIndex = offset;
            _editor.ScrollToLine(Math.Max(0, line - 1));
        }

        private void RefreshWorkspaceTree()
        {
            try
            {
                UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
                ProjectTreeHelper.PopulateTree(_fileTree, _workspaceRoot, ui);
                RefreshEdkModules();
            }
            catch (Exception ex)
            {
                _statusText.Text = "Workspace scan failed: " + ex.Message;
            }
        }

        private void RefreshEdkModules()
        {
            _discoveredEdkModules.Clear();
            WorkspaceEntry edkRoot = EraWorkspaceService.ScanExternalEdk(_workspaceRoot);
            if (edkRoot != null && edkRoot.Children.Count > 0)
            {
                WorkspaceEntry sdkNode = edkRoot.Children[0];
                for (int i = 0; i < sdkNode.Children.Count; i++)
                {
                    WorkspaceEntry mod = sdkNode.Children[i];
                    var fileNames = new List<string>(mod.Children.Count);
                    for (int f = 0; f < mod.Children.Count; f++)
                    {
                        fileNames.Add(System.IO.Path.GetFileNameWithoutExtension(mod.Children[f].Name));
                    }
                    _discoveredEdkModules.Add(new EdkModuleRowInfo
                    {
                        ModuleName = mod.Name,
                        Version = "0.3.0",
                        FilesSummary = string.Join(", ", fileNames.ToArray()),
                        Entry = mod
                    });
                }
            }
            _edkModulesTab.Header = string.Format(
                CultureInfo.InvariantCulture,
                "EDK Modules ({0})",
                _discoveredEdkModules.Count);
            RebuildEdkModulesUi();
        }

        private void RebuildEdkModulesUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _edkModulesList.Items.Clear();
            if (_discoveredEdkModules.Count == 0)
            {
                var emptyItem = new ListBoxItem
                {
                    Content = "No EDK modules discovered under current workspace or ERA_EDK_DIR.",
                    Foreground = ui.Muted,
                    IsEnabled = false
                };
                _edkModulesList.Items.Add(emptyItem);
                return;
            }

            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo info = _discoveredEdkModules[i];
                var rowGrid = new Grid { Margin = new Thickness(4, 2, 4, 2) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });

                var modText = new TextBlock
                {
                    Text = info.ModuleName,
                    Foreground = syn.Type,
                    FontWeight = FontWeights.SemiBold
                };
                Grid.SetColumn(modText, 0);
                rowGrid.Children.Add(modText);

                var verText = new TextBlock
                {
                    Text = info.Version,
                    Foreground = ui.Text
                };
                Grid.SetColumn(verText, 1);
                rowGrid.Children.Add(verText);

                var filesText = new TextBlock
                {
                    Text = info.FilesSummary,
                    Foreground = ui.Muted,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(filesText, 2);
                rowGrid.Children.Add(filesText);

                var statusText = new TextBlock
                {
                    Text = "Loaded [RO]",
                    Foreground = syn.String
                };
                Grid.SetColumn(statusText, 3);
                rowGrid.Children.Add(statusText);

                var item = new ListBoxItem
                {
                    Content = rowGrid,
                    Tag = info,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                _edkModulesList.Items.Add(item);
            }
        }

        public void NewFile()
        {
            CreateNewUntitledFile();
        }

        private void LoadSampleSnippet()
        {
            if (!LoadTemplateById("core_arithmetic"))
            {
                OpenOrActivateTab("template://core_arithmetic", null, "sample.era", EditorHelper.DefaultSampleCode, false, true);
            }
        }

        private void OpenWorkspaceFolderPrompt()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select ERA Workspace Folder",
                InitialDirectory = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory,
                ValidateNames = false,
                CheckFileExists = false,
                CheckPathExists = true,
                FileName = "Select Workspace Folder"
            };
            bool? ok = dlg.ShowDialog(this);
            if (ok == true && !string.IsNullOrEmpty(dlg.FileName))
            {
                string chosenDir = System.IO.Path.GetDirectoryName(dlg.FileName);
                if (!string.IsNullOrEmpty(chosenDir) && Directory.Exists(chosenDir))
                {
                    SetWorkspaceFolder(chosenDir);
                }
            }
        }

        private void OpenFileDialogPrompt()
        {
            var dlg = new OpenFileDialog
            {
                InitialDirectory = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory,
                Filter = "ERA files (*.era;*.erab)|*.era;*.erab|All files (*.*)|*.*"
            };
            bool? ok = dlg.ShowDialog(this);
            if (ok == true)
            {
                if (string.Equals(System.IO.Path.GetExtension(dlg.FileName), ".erab", StringComparison.OrdinalIgnoreCase))
                {
                    InspectErabFile(dlg.FileName);
                }
                else
                {
                    LoadFile(dlg.FileName, false);
                }
            }
        }

        private void LoadFile(string path, bool isReadOnly)
        {
            try
            {
                string fullPath = System.IO.Path.GetFullPath(path);
                string content = File.ReadAllText(fullPath, Encoding.UTF8);
                string title = System.IO.Path.GetFileName(fullPath);
                OpenOrActivateTab(fullPath, fullPath, title, content, isReadOnly, false);
                if (isReadOnly)
                {
                    _statusText.Text = "Reader Mode (EDK): " + fullPath;
                }
                else
                {
                    RecordRecentFilePath(fullPath);
                    _statusText.Text = "Opened " + fullPath;
                }
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Failed to open file: " + ex.Message;
                SelectDockTab(0);
            }
        }

        private void OpenOrActivateTab(string key, string filePath, string title, string content, bool isReadOnly, bool resetExistingContent)
        {
            SaveActiveTabState();

            OpenEditorTab existing = FindTabByKey(key);
            if (existing == null)
            {
                existing = new OpenEditorTab
                {
                    Key = key,
                    FilePath = filePath,
                    Title = title,
                    Content = content ?? string.Empty,
                    IsDirty = false,
                    IsReadOnly = isReadOnly,
                    CaretIndex = 0
                };
                _openTabs.Add(existing);
            }
            else if (resetExistingContent || !existing.IsDirty)
            {
                existing.FilePath = filePath;
                existing.Title = title;
                existing.Content = content ?? string.Empty;
                existing.IsReadOnly = isReadOnly;
                existing.IsDirty = false;
            }

            ActivateTab(existing);
        }

        private void ActivateTab(OpenEditorTab tab)
        {
            if (tab == null)
            {
                return;
            }

            if (_activeTab != null && _activeTab != tab)
            {
                SaveActiveTabState();
            }

            _activeTab = tab;
            _currentFilePath = tab.FilePath;
            _isReadOnlyFile = tab.IsReadOnly;
            _isDirty = tab.IsDirty;
            _editor.IsReadOnly = tab.IsReadOnly;
            SetEditorText(tab.Content);

            int safeCaret = Math.Max(0, Math.Min(tab.CaretIndex, _editor.Text.Length));
            _editor.CaretIndex = safeCaret;
            EditorHelper.GetLineColumn(_editor.Text, safeCaret, out _lastCursorLine, out _lastCursorCol);
            UpdateStatusBarRight();
            UpdateActiveLineBand();

            UpdateFileHeader();
            RunAnalyze();
        }

        private void CloseActiveTab()
        {
            if (_activeTab != null)
            {
                CloseTab(_activeTab);
            }
        }

        private void CloseTab(OpenEditorTab tab)
        {
            if (tab == null || _openTabs.Count <= 1)
            {
                return;
            }
            int idx = _openTabs.IndexOf(tab);
            if (idx < 0)
            {
                return;
            }
            _openTabs.RemoveAt(idx);
            if (_activeTab == tab)
            {
                int nextIdx = idx < _openTabs.Count ? idx : (_openTabs.Count - 1);
                _activeTab = null;
                ActivateTab(_openTabs[nextIdx]);
            }
            else
            {
                RebuildOpenTabsUi();
            }
        }

        private void SaveActiveTabState()
        {
            if (_activeTab == null)
            {
                return;
            }
            _activeTab.Content = _editor.Text ?? string.Empty;
            _activeTab.IsDirty = _isDirty;
            _activeTab.CaretIndex = _editor.CaretIndex;
        }

        private OpenEditorTab FindTabByKey(string key)
        {
            for (int i = 0; i < _openTabs.Count; i++)
            {
                if (string.Equals(_openTabs[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return _openTabs[i];
                }
            }
            return null;
        }

        private void RebuildOpenTabsUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            _openTabsPanel.Children.Clear();

            for (int i = 0; i < _openTabs.Count; i++)
            {
                OpenEditorTab tab = _openTabs[i];
                bool isActive = (tab == _activeTab);

                var tabBorder = new Border
                {
                    Background = isActive ? ui.Editor : Brushes.Transparent,
                    BorderBrush = isActive ? ui.Accent : Brushes.Transparent,
                    BorderThickness = new Thickness(0, 0, 0, 2),
                    Margin = new Thickness(0, 0, 2, 0)
                };

                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var selectBtn = new Button
                {
                    Style = _editorTabButtonStyle,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(10, 6, (_openTabs.Count > 1 ? 4 : 10), 6),
                    Cursor = Cursors.Hand
                };

                var labelRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (tab.IsDirty)
                {
                    labelRow.Children.Add(new Ellipse
                    {
                        Width = 7,
                        Height = 7,
                        Fill = ui.Orange,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                string tabLabel = tab.IsReadOnly ? (tab.Title + " [READ-ONLY EDK]") : tab.Title;
                labelRow.Children.Add(new TextBlock
                {
                    Text = tabLabel,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    Foreground = isActive ? ui.Text : ui.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                });

                selectBtn.Content = labelRow;
                OpenEditorTab capturedTab = tab;
                selectBtn.Click += delegate { ActivateTab(capturedTab); };
                row.Children.Add(selectBtn);

                if (_openTabs.Count > 1)
                {
                    var closeBtn = new Button
                    {
                        Content = "\u00D7",
                        Style = _editorTabButtonStyle,
                        Background = Brushes.Transparent,
                        Foreground = ui.Muted,
                        BorderThickness = new Thickness(0),
                        FontSize = 12,
                        Padding = new Thickness(4, 4, 8, 4),
                        Cursor = Cursors.Hand
                    };
                    closeBtn.Click += delegate { CloseTab(capturedTab); };
                    row.Children.Add(closeBtn);
                }

                tabBorder.Child = row;
                _openTabsPanel.Children.Add(tabBorder);
            }
        }

        private void RebuildBreadcrumbUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _breadcrumbPanel.Children.Clear();
            List<string> segments = EditorHelper.BuildBreadcrumbSegments(_workspaceRoot, _currentFilePath, _isReadOnlyFile, _activeSymbolName);
            if (string.IsNullOrEmpty(_currentFilePath) && _activeTab != null && !string.IsNullOrEmpty(_activeTab.Title))
            {
                for (int s = 0; s < segments.Count; s++)
                {
                    if (string.Equals(segments[s], "<untitled.era>", StringComparison.Ordinal))
                    {
                        segments[s] = _activeTab.Title;
                        break;
                    }
                }
            }
            _breadcrumbPlainText = string.Join(" > ", segments.ToArray());

            for (int i = 0; i < segments.Count; i++)
            {
                if (i > 0)
                {
                    _breadcrumbPanel.Children.Add(new TextBlock
                    {
                        Text = " > ",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        Foreground = ui.Muted,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                bool isSymbolSegment = !string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 1;
                bool isFileSegment = (!string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 2) ||
                                     (string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 1);

                Brush segBrush = ui.Muted;
                if (isSymbolSegment)
                {
                    segBrush = syn.Type;
                }
                else if (isFileSegment)
                {
                    segBrush = ui.Text;
                }

                _breadcrumbPanel.Children.Add(new TextBlock
                {
                    Text = segments[i],
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    Foreground = segBrush,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
        }

        private bool SaveCurrentFile()
        {
            if (_isReadOnlyFile)
            {
                _statusText.Text = "Read-only EDK library file cannot be edited. Use Save As... to save a copy.";
                return false;
            }
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                return SaveAsPrompt();
            }
            return SaveFileToPath(_currentFilePath);
        }

        private bool SaveAsPrompt()
        {
            string defaultName = "program.era";
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                defaultName = System.IO.Path.GetFileName(_currentFilePath);
            }
            else if (_activeTab != null && !string.IsNullOrEmpty(_activeTab.Title) && !_activeTab.Title.StartsWith("<", StringComparison.Ordinal))
            {
                defaultName = _activeTab.Title;
            }

            string initialDir = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory;
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                string parent = System.IO.Path.GetDirectoryName(_currentFilePath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    initialDir = parent;
                }
            }

            var dlg = new SaveFileDialog
            {
                Title = "Save ERA Source File As",
                InitialDirectory = initialDir,
                Filter = "ERA source (*.era)|*.era|All files (*.*)|*.*",
                FileName = defaultName
            };
            if (dlg.ShowDialog(this) != true || string.IsNullOrEmpty(dlg.FileName))
            {
                return false;
            }
            return SaveFileToPath(dlg.FileName);
        }

        private void InspectErabFile(string erabPath)
        {
            try
            {
                _bytecodeBox.Text = ErabDisassembler.DisassembleFile(erabPath);
                SelectDockTab(2);
                _statusText.Text = "Inspected .erab: " + erabPath;
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Failed to inspect .erab: " + ex.Message;
                SelectDockTab(0);
            }
        }

        private AnalyzeResult RunAnalyze()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            AnalyzeResult res = EraWorkspaceService.Analyze(targetPath, _editor.Text);

            _outlineList.Items.Clear();
            _activeSymbolName = res.Symbols.Count > 0 ? (res.Symbols[0].Name + "()") : string.Empty;
            for (int i = 0; i < res.Symbols.Count; i++)
            {
                FunctionSymbolInfo sym = res.Symbols[i];
                var item = new ListBoxItem
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "L{0}: {1}", sym.Line, sym.Signature),
                    Foreground = syn.Function,
                    Tag = sym
                };
                _outlineList.Items.Add(item);
            }

            _diagnosticsList.Items.Clear();
            for (int i = 0; i < res.Diagnostics.Count; i++)
            {
                UdeDiagnostic diag = res.Diagnostics[i];
                var item = new ListBoxItem
                {
                    Content = diag.ToString(),
                    Foreground = ui.Error,
                    Tag = diag
                };
                _diagnosticsList.Items.Add(item);
            }
            _diagnosticsTab.Header = string.Format(
                CultureInfo.InvariantCulture,
                "Diagnostics ({0})",
                res.Diagnostics.Count);

            if (_isReadOnlyFile)
            {
                if (res.Success)
                {
                    _bytecodeBox.Text = res.Disassembly;
                }
                SetStatusBadge(StatusBadgeKind.ReaderMode, "READER MODE");
            }
            else if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                SetStatusBadge(
                    StatusBadgeKind.Pass,
                    string.Format(CultureInfo.InvariantCulture, "OK ({0} tokens)", res.TokenCount));
            }
            else
            {
                SetStatusBadge(
                    StatusBadgeKind.Error,
                    string.Format(CultureInfo.InvariantCulture, "{0} ERROR", res.Diagnostics.Count));
            }

            RebuildBreadcrumbUi();
            return res;
        }

        private void BuildCurrentErab()
        {
            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            string outErab = ResolveOutputErabPath();
            RunResult res = EraWorkspaceService.CompileAndWrite(targetPath, _editor.Text, outErab);
            ApplyRunResult(res, false);
        }

        private void RunCurrentProgram()
        {
            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            string outErab = ResolveOutputErabPath();
            RunResult res = EraWorkspaceService.CompileAndRun(targetPath, _editor.Text, outErab);
            ApplyRunResult(res, true);
        }

        private void ApplyRunResult(RunResult res, bool executed)
        {
            if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                _diagnosticsList.Items.Clear();
                _diagnosticsTab.Header = "Diagnostics (0)";
                var sb = new StringBuilder();
                if (executed)
                {
                    sb.Append(res.Stdout);
                    if (!res.Stdout.EndsWith("\n", StringComparison.Ordinal))
                    {
                        sb.AppendLine();
                    }
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "[era] exited with code 0 ({0} bytes .erab, {1} ms)",
                        res.BytecodeSize,
                        res.ElapsedMs);
                }
                else
                {
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "[erac] wrote {0} ({1} bytes, {2} ms)",
                        res.OutputErabPath,
                        res.BytecodeSize,
                        res.ElapsedMs);
                }
                _consoleBox.Text = sb.ToString();
                SelectDockTab(0);
                if (_isReadOnlyFile)
                {
                    SetStatusBadge(StatusBadgeKind.ReaderMode, "READER MODE");
                }
                else
                {
                    SetStatusBadge(StatusBadgeKind.Pass, executed ? "RUN OK" : "BUILD OK");
                }
                _statusText.Text = "Compiled to " + res.OutputErabPath + " \u2022 EDK 0.3.0";
            }
            else
            {
                _consoleBox.Text = res.ErrorText;
                SelectDockTab(res.Diagnostics.Count > 0 ? 1 : 0);
                SetStatusBadge(StatusBadgeKind.Error, "FAILED");
                _statusText.Text = "Failed (" + res.ExitCode.ToString(CultureInfo.InvariantCulture) + ")";
            }
        }

        private string ResolveOutputErabPath()
        {
            if (!_isReadOnlyFile && !string.IsNullOrEmpty(_currentFilePath))
            {
                return System.IO.Path.ChangeExtension(_currentFilePath, ".erab");
            }
            return System.IO.Path.Combine(_workspaceRoot, System.IO.Path.Combine("build", "ude_scratch.erab"));
        }

        private void SetEditorText(string content)
        {
            _suppressTextEvents = true;
            _editor.Text = content ?? string.Empty;
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            _suppressTextEvents = false;
        }

        private void RefreshSyntaxHighlighting()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);
            SyntaxHighlighter.ApplyHighlighting(_highlightBlock, _editor.Text ?? string.Empty, syn, ui);
        }

        private void UpdateActiveLineBand()
        {
            double bandWidth = _editorStageGrid.ActualWidth > 0 ? _editorStageGrid.ActualWidth : 1200.0;
            double lineHeight = _editorFontSize * _editor.FontFamily.LineSpacing;
            if (lineHeight < _editorFontSize + 2.0)
            {
                lineHeight = _editorFontSize + 4.0;
            }

            double top = 10.0;
            bool resolvedFromCaret = false;
            try
            {
                int safeIndex = Math.Max(0, Math.Min(_editor.CaretIndex, (_editor.Text ?? string.Empty).Length));
                Rect caretRect = _editor.GetRectFromCharacterIndex(safeIndex);
                if (!caretRect.IsEmpty && !double.IsInfinity(caretRect.Top) && !double.IsNaN(caretRect.Top) && caretRect.Height > 0.0)
                {
                    top = caretRect.Top;
                    lineHeight = caretRect.Height;
                    resolvedFromCaret = true;
                }
            }
            catch (Exception)
            {
                resolvedFromCaret = false;
            }

            if (!resolvedFromCaret)
            {
                double scrollY = _editorScroll != null ? _editorScroll.VerticalOffset : 0.0;
                int safeLine = _lastCursorLine > 0 ? _lastCursorLine : 1;
                top = 10.0 + ((safeLine - 1) * lineHeight) - scrollY;
            }

            _activeLineBand.Width = bandWidth;
            _activeLineBand.Height = Math.Max(_editorFontSize + 2.0, lineHeight);
            Canvas.SetLeft(_activeLineBand, 0.0);
            Canvas.SetTop(_activeLineBand, top);
        }

        private void UpdateFileHeader()
        {
            RebuildOpenTabsUi();
            RebuildBreadcrumbUi();
        }

        private void SetStatusBadge(StatusBadgeKind kind, string label)
        {
            _badgeKind = kind;
            _badgeLabel = label ?? string.Empty;
            _badgeText.Text = _badgeLabel;
            ApplyBadgeTheme(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ApplyBadgeTheme(UiPalette ui)
        {
            _badgeText.Text = _badgeLabel;
            switch (_badgeKind)
            {
                case StatusBadgeKind.ReaderMode:
                    _badgeBorder.Background = ui.OrangeSoft;
                    _badgeText.Foreground = ui.Orange;
                    break;
                case StatusBadgeKind.Error:
                    _badgeBorder.Background = ui.ErrorSoft;
                    _badgeText.Foreground = ui.Error;
                    break;
                case StatusBadgeKind.Pass:
                case StatusBadgeKind.Ready:
                default:
                    _badgeBorder.Background = ui.PassSoft;
                    _badgeText.Foreground = ui.Pass;
                    break;
            }
        }

        private void ApplyWrapButtonTheme(UiPalette ui)
        {
            if (_wordWrapEnabled)
            {
                _wrapToggleBtn.Background = ui.AccentSoft;
                _wrapToggleBtn.Foreground = ui.Accent;
                _wrapToggleBtn.BorderBrush = ui.Accent;
            }
            else
            {
                _wrapToggleBtn.Background = ui.Chrome;
                _wrapToggleBtn.Foreground = ui.Muted;
                _wrapToggleBtn.BorderBrush = ui.Border;
            }
        }

        private void SyncThemeComboSelection()
        {
            _suppressThemeEvents = true;
            try
            {
                for (int i = 0; i < _syntaxThemeCombo.Items.Count; i++)
                {
                    var item = _syntaxThemeCombo.Items[i] as ComboBoxItem;
                    if (item != null && item.Tag is SyntaxThemeKind && (SyntaxThemeKind)item.Tag == _syntaxTheme)
                    {
                        _syntaxThemeCombo.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _suppressThemeEvents = false;
            }
        }

        private void UpdateDockTabStyles()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            for (int i = 0; i < _bottomTabs.Items.Count; i++)
            {
                var tab = _bottomTabs.Items[i] as TabItem;
                if (tab == null)
                {
                    continue;
                }
                bool isSelected = (i == _bottomTabs.SelectedIndex);
                tab.Background = isSelected ? ui.Panel : Brushes.Transparent;
                tab.Foreground = isSelected ? ui.Text : ui.Muted;
                tab.BorderBrush = isSelected ? ui.Accent : Brushes.Transparent;
            }
        }

        private void UpdateStatusBarRight()
        {
            _cursorText.Text = EditorHelper.FormatStatusRight(
                _lastCursorLine,
                _lastCursorCol,
                _syntaxTheme,
                _colorMode);
        }

        private void BuildMainMenuBar()
        {
            _mainMenu.FontSize = 12;

            // 1. File Menu
            _fileMenuItem.Header = "_File";
            _fileMenuItem.Items.Add(CreateMenuAction("New Blank File", "Ctrl+N", delegate { CreateNewUntitledFile(); }));

            _newFromTemplateMenuItem.Header = "New from Template";
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                string capturedId = tmpl.Id;
                MenuItem tmplItem = CreateMenuAction(
                    tmpl.DisplayName,
                    tmpl.SuggestedFileName,
                    delegate { LoadTemplateById(capturedId); });
                if (!string.IsNullOrEmpty(tmpl.Description))
                {
                    tmplItem.ToolTip = tmpl.Description;
                }
                _newFromTemplateMenuItem.Items.Add(tmplItem);
            }
            _fileMenuItem.Items.Add(_newFromTemplateMenuItem);
            _fileMenuItem.Items.Add(new Separator());
            _fileMenuItem.Items.Add(CreateMenuAction("Open File...", "Ctrl+O", delegate { OpenFileDialogPrompt(); }));
            _fileMenuItem.Items.Add(CreateMenuAction("Open Workspace Folder...", "Ctrl+Shift+O", delegate { OpenWorkspaceFolderPrompt(); }));

            _recentFilesMenuItem.Header = "Recent Files";
            RebuildRecentFilesMenu(_recentFilesMenuItem);
            _fileMenuItem.Items.Add(_recentFilesMenuItem);

            _fileMenuItem.Items.Add(new Separator());
            _fileMenuItem.Items.Add(CreateMenuAction("Save", "Ctrl+S", delegate { SaveCurrentFile(); }));
            _fileMenuItem.Items.Add(CreateMenuAction("Save As...", "Ctrl+Shift+S", delegate { SaveAsPrompt(); }));
            _fileMenuItem.Items.Add(CreateMenuAction("Close Tab", "Ctrl+W", delegate { CloseActiveTab(); }));

            // 2. Edit Menu
            _editMenuItem.Header = "_Edit";
            _editMenuItem.Items.Add(CreateMenuAction("Undo", "Ctrl+Z", delegate { if (_editor.CanUndo) _editor.Undo(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Redo", "Ctrl+Y", delegate { if (_editor.CanRedo) _editor.Redo(); }));
            _editMenuItem.Items.Add(new Separator());
            _editMenuItem.Items.Add(CreateMenuAction("Cut", "Ctrl+X", delegate { _editor.Cut(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Copy", "Ctrl+C", delegate { _editor.Copy(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Paste", "Ctrl+V", delegate { _editor.Paste(); }));
            _editMenuItem.Items.Add(new Separator());
            _editMenuItem.Items.Add(CreateMenuAction("Select All", "Ctrl+A", delegate { _editor.SelectAll(); }));

            // 3. Samples & EDK Menu
            _samplesMenuItem.Header = "_Samples & EDK";
            _samplesMenuItem.Items.Add(CreateMenuAction("v0.2.0 Core Arithmetic", "sample.era", delegate { LoadTemplateById("core_arithmetic"); }));
            _samplesMenuItem.Items.Add(CreateMenuAction("EDK v0.3.0 Showcase", "edk_demo.era", delegate { LoadTemplateById("edk_showcase"); }));
            _samplesMenuItem.Items.Add(CreateMenuAction("Type & Constructor", "student_model.era", delegate { LoadTemplateById("type_model"); }));
            _samplesMenuItem.Items.Add(CreateMenuAction("Collections Pipeline", "pipeline.era", delegate { LoadTemplateById("service_pipeline"); }));
            _samplesMenuItem.Items.Add(new Separator());
            _samplesMenuItem.Items.Add(CreateMenuAction("Inspect EDK Modules", "Dock", delegate { SelectDockTab(3); }));

            // 4. Build & Run Menu
            _buildRunMenuItem.Header = "_Build & Run";
            _buildRunMenuItem.Items.Add(CreateMenuAction("Check", "F7", delegate { RunAnalyze(); }));
            _buildRunMenuItem.Items.Add(CreateMenuAction("Build .erab", "Ctrl+B", delegate { BuildCurrentErab(); }));
            _buildRunMenuItem.Items.Add(CreateMenuAction("Run on EVM", "F5", delegate { RunCurrentProgram(); }));
            _buildRunMenuItem.Items.Add(new Separator());
            _buildRunMenuItem.Items.Add(CreateMenuAction("Clear Console", "Ctrl+L", delegate { ClearConsole(); }));

            // 5. View Menu
            _viewMenuItem.Header = "_View";
            _viewMenuItem.Items.Add(CreateMenuAction("Dark Mode", string.Empty, delegate { SetColorMode(UiColorMode.Dark); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Light Mode", string.Empty, delegate { SetColorMode(UiColorMode.Light); }));
            _viewMenuItem.Items.Add(new Separator());

            _syntaxThemeMenuItem.Header = "Syntax Theme";
            SyntaxThemeKind[] allThemes = ThemeManager.GetAllSyntaxThemes();
            for (int i = 0; i < allThemes.Length; i++)
            {
                SyntaxThemeKind capturedTheme = allThemes[i];
                _syntaxThemeMenuItem.Items.Add(CreateMenuAction(
                    ThemeManager.GetDisplayName(capturedTheme),
                    string.Empty,
                    delegate { SetSyntaxTheme(capturedTheme); }));
            }
            _viewMenuItem.Items.Add(_syntaxThemeMenuItem);
            _viewMenuItem.Items.Add(new Separator());
            _viewMenuItem.Items.Add(CreateMenuAction("Zoom In (A+)", string.Empty, delegate { IncreaseFontSize(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Zoom Out (A-)", string.Empty, delegate { DecreaseFontSize(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Toggle Word Wrap", string.Empty, delegate { ToggleWordWrap(); }));

            _mainMenu.Items.Add(_fileMenuItem);
            _mainMenu.Items.Add(_editMenuItem);
            _mainMenu.Items.Add(_samplesMenuItem);
            _mainMenu.Items.Add(_buildRunMenuItem);
            _mainMenu.Items.Add(_viewMenuItem);
        }

        private ContextMenu BuildNewDropdownMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(CreateMenuAction("New Blank Untitled File", "Ctrl+N", delegate { CreateNewUntitledFile(); }));
            menu.Items.Add(new Separator());

            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                string capturedId = tmpl.Id;
                MenuItem item = CreateMenuAction(
                    tmpl.DisplayName,
                    tmpl.SuggestedFileName,
                    delegate { LoadTemplateById(capturedId); });
                if (!string.IsNullOrEmpty(tmpl.Description))
                {
                    item.ToolTip = tmpl.Description;
                }
                menu.Items.Add(item);
            }
            return menu;
        }

        private ContextMenu BuildSampleDropdownMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(CreateMenuAction("EDK v0.3.0 Showcase", "edk_demo.era", delegate { LoadTemplateById("edk_showcase"); }));
            menu.Items.Add(CreateMenuAction("Core Arithmetic (Default)", "sample.era", delegate { LoadTemplateById("core_arithmetic"); }));
            menu.Items.Add(CreateMenuAction("Type & Constructor", "student_model.era", delegate { LoadTemplateById("type_model"); }));
            menu.Items.Add(CreateMenuAction("Collections Pipeline", "pipeline.era", delegate { LoadTemplateById("service_pipeline"); }));
            return menu;
        }

        private ContextMenu BuildOpenDropdownMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(CreateMenuAction("Open File...", "Ctrl+O", delegate { OpenFileDialogPrompt(); }));
            menu.Items.Add(CreateMenuAction("Open Workspace Folder...", "Ctrl+Shift+O", delegate { OpenWorkspaceFolderPrompt(); }));
            menu.Items.Add(CreateMenuAction("Refresh Explorer", string.Empty, delegate { RefreshWorkspaceTree(); }));
            menu.Items.Add(new Separator());

            var recentSub = new MenuItem { Header = "Recent Files" };
            RebuildRecentFilesMenu(recentSub);
            menu.Items.Add(recentSub);
            return menu;
        }

        private ContextMenu BuildSaveDropdownMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(CreateMenuAction("Save", "Ctrl+S", delegate { SaveCurrentFile(); }));
            menu.Items.Add(CreateMenuAction("Save As...", "Ctrl+Shift+S", delegate { SaveAsPrompt(); }));
            return menu;
        }

        private void OpenToolbarDropdown(Button anchor, ContextMenu menu)
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            ThemeManager.ApplyContextMenuTheme(menu, ui);
            ApplyMenuTreeStyles(menu.Items, ui);
            menu.PlacementTarget = anchor;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void RecordRecentFilePath(string fullPath)
        {
            EnterpriseTemplates.RecordRecentFile(_recentFiles, fullPath, 10);
            RebuildRecentFilesMenu(_recentFilesMenuItem);
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            ApplyMenuTreeStyles(_recentFilesMenuItem.Items, ui);
        }

        private void RebuildRecentFilesMenu(MenuItem targetMenu)
        {
            if (targetMenu == null)
            {
                return;
            }
            targetMenu.Items.Clear();
            if (_recentFiles.Count == 0)
            {
                var emptyItem = new MenuItem
                {
                    Header = "(No recent files)",
                    IsEnabled = false
                };
                targetMenu.Items.Add(emptyItem);
                return;
            }

            for (int i = 0; i < _recentFiles.Count; i++)
            {
                string capturedPath = _recentFiles[i];
                string fileName = System.IO.Path.GetFileName(capturedPath);
                MenuItem item = CreateMenuAction(fileName, string.Empty, delegate
                {
                    if (File.Exists(capturedPath))
                    {
                        LoadFile(capturedPath, false);
                    }
                    else
                    {
                        _statusText.Text = "File not found: " + capturedPath;
                    }
                });
                item.ToolTip = capturedPath;
                targetMenu.Items.Add(item);
            }
        }

        private static MenuItem CreateMenuAction(string header, string gestureText, RoutedEventHandler onClick)
        {
            var item = new MenuItem
            {
                Header = header
            };
            if (!string.IsNullOrEmpty(gestureText))
            {
                item.InputGestureText = gestureText;
            }
            if (onClick != null)
            {
                item.Click += onClick;
            }
            return item;
        }

        private static void ApplyMenuTreeStyles(ItemCollection items, UiPalette ui)
        {
            if (items == null)
            {
                return;
            }
            Style menuItemStyle = ThemeManager.CreateMenuItemStyle(ui);
            ApplyMenuTreeStylesCore(items, menuItemStyle, ui);
        }

        private static void ApplyMenuTreeStylesCore(ItemCollection items, Style menuItemStyle, UiPalette ui)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var mi = items[i] as MenuItem;
                if (mi != null)
                {
                    mi.ClearValue(Control.BackgroundProperty);
                    mi.ClearValue(Control.ForegroundProperty);
                    mi.Style = menuItemStyle;
                    mi.ItemContainerStyle = menuItemStyle;
                    ApplyControlSelectionColors(mi, ui);
                    if (mi.Items.Count > 0)
                    {
                        ApplyMenuTreeStylesCore(mi.Items, menuItemStyle, ui);
                    }
                    continue;
                }
            }
        }

        private Button AddToolbarButton(Panel panel, string text, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Style = _flatButtonStyle,
                FontSize = 12,
                Margin = new Thickness(0, 0, 5, 0),
                Padding = new Thickness(9, 4, 9, 4),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            if (onClick != null)
            {
                btn.Click += onClick;
            }
            panel.Children.Add(btn);
            _toolbarButtons.Add(btn);
            return btn;
        }

        private void ConfigureMiniControlButton(Button btn, string text, RoutedEventHandler onClick)
        {
            btn.Content = text;
            btn.Style = _flatButtonStyle;
            btn.FontFamily = new FontFamily("Consolas");
            btn.FontSize = 11.5;
            btn.Margin = new Thickness(4, 0, 0, 0);
            btn.Padding = new Thickness(7, 2, 7, 2);
            btn.BorderThickness = new Thickness(1);
            btn.Cursor = Cursors.Hand;
            btn.Click += onClick;
        }

        private void ConfigureDockTab(TabItem tab, string header, object content)
        {
            tab.Header = header;
            tab.Content = content;
            tab.Style = _dockTabItemStyle;
            tab.FontSize = 12;
            tab.FontWeight = FontWeights.SemiBold;
            tab.Cursor = Cursors.Hand;
        }

        private static void ConfigureSectionHeader(Border border, TextBlock label, string title)
        {
            border.BorderThickness = new Thickness(0, 1, 0, 1);
            border.Padding = new Thickness(10, 5, 10, 5);
            label.Text = title;
            label.FontSize = 11;
            label.FontWeight = FontWeights.SemiBold;
            border.Child = label;
        }

        private static void ConfigureLegendToken(TextBlock tb, string text, FontWeight weight, FontStyle style, double rightMargin)
        {
            tb.Text = text;
            tb.FontFamily = new FontFamily("Consolas");
            tb.FontSize = 11;
            tb.FontWeight = weight;
            tb.FontStyle = style;
            tb.Margin = new Thickness(0, 0, rightMargin, 0);
            tb.VerticalAlignment = VerticalAlignment.Center;
        }

        private static void ConfigureReadOnlyTextBox(TextBox box)
        {
            box.IsReadOnly = true;
            box.BorderThickness = new Thickness(0);
            box.FontFamily = new FontFamily("Consolas");
            box.FontSize = 12.5;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.Padding = new Thickness(10);
        }

        private static void ApplyControlSelectionColors(FrameworkElement control, UiPalette ui)
        {
            control.Resources[SystemColors.HighlightBrushKey] = ui.AccentSoft;
            control.Resources[SystemColors.HighlightTextBrushKey] = ui.Accent;
            control.Resources[SystemColors.WindowBrushKey] = ui.Panel;
            control.Resources[SystemColors.WindowTextBrushKey] = ui.Text;
            control.Resources[SystemColors.ControlBrushKey] = ui.Chrome;
            control.Resources[SystemColors.ControlTextBrushKey] = ui.Text;
        }

        private static Style CreateFlatButtonStyle(double cornerRadius)
        {
            var style = new Style(typeof(Button));
            var template = new ControlTemplate(typeof(Button));

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);

            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static Style CreateFlatTabItemStyle()
        {
            var style = new Style(typeof(TabItem));
            var template = new ControlTemplate(typeof(TabItem));

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(12, 6, 12, 6));
            borderFactory.SetValue(Border.MarginProperty, new Thickness(0, 0, 4, 0));

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);

            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static Style CreateOverlayEditorStyle()
        {
            var style = new Style(typeof(TextBox));
            var template = new ControlTemplate(typeof(TextBox));

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

            var scrollFactory = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            scrollFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            scrollFactory.SetValue(Control.PaddingProperty, new Thickness(0));
            scrollFactory.SetValue(Control.FocusableProperty, false);
            scrollFactory.SetValue(Control.BackgroundProperty, Brushes.Transparent);

            borderFactory.AppendChild(scrollFactory);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static Style CreateDockTabControlStyle(UiPalette ui)
        {
            var style = new Style(typeof(TabControl));
            var template = new ControlTemplate(typeof(TabControl));

            var dockFactory = new FrameworkElementFactory(typeof(DockPanel));
            dockFactory.SetValue(DockPanel.LastChildFillProperty, true);

            var headerBorder = new FrameworkElementFactory(typeof(Border));
            headerBorder.SetValue(DockPanel.DockProperty, Dock.Top);
            headerBorder.SetValue(Border.BackgroundProperty, ui.Panel);
            headerBorder.SetValue(Border.BorderBrushProperty, ui.Border);
            headerBorder.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            headerBorder.SetValue(Border.PaddingProperty, new Thickness(6, 0, 120, 0));

            var tabPanel = new FrameworkElementFactory(typeof(TabPanel));
            tabPanel.SetValue(Panel.IsItemsHostProperty, true);
            headerBorder.AppendChild(tabPanel);
            dockFactory.AppendChild(headerBorder);

            var contentBorder = new FrameworkElementFactory(typeof(Border));
            contentBorder.SetValue(Border.BackgroundProperty, ui.Editor);
            contentBorder.SetValue(Border.BorderThicknessProperty, new Thickness(0));

            var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
            contentPresenter.SetValue(ContentPresenter.ContentSourceProperty, "SelectedContent");
            contentBorder.AppendChild(contentPresenter);
            dockFactory.AppendChild(contentBorder);

            template.VisualTree = dockFactory;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
            {
                return null;
            }
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                T typed = child as T;
                if (typed != null)
                {
                    return typed;
                }
                T nested = FindVisualChild<T>(child);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }
    }

    public static class UdeDesktopMain
    {
        [STAThread]
        public static int Run(string[] args)
        {
            string workspaceRoot = (args != null && args.Length > 0 && !string.IsNullOrEmpty(args[0]))
                ? args[0]
                : Environment.CurrentDirectory;

            var app = Application.Current;
            var window = new EraIdeWindow(workspaceRoot);
            if (app == null)
            {
                app = new Application();
                app.Run(window);
            }
            else
            {
                window.ShowDialog();
            }
            return 0;
        }
    }
}
