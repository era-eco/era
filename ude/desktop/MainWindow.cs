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
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Era.Ude.Core;
using Microsoft.Win32;

namespace Era.Ude.Desktop
{
    public enum SidebarPanelKind
    {
        Explorer = 0,
        Outline = 1,
        Edk = 2,
        Templates = 3
    }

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

        private enum QuickItemKind
        {
            WorkspaceFile = 0,
            EdkFile = 1,
            Template = 2,
            Command = 3
        }

        private sealed class QuickSwitchEntry
        {
            public QuickItemKind Kind;
            public string Category;
            public string Title;
            public string Detail;
            public string TargetPath;
            public string TemplateId;
            public string CommandId;
            public bool IsReadOnly;
            public string DisplayLabel;
        }

        private string _workspaceRoot;
        private string _currentFilePath;
        private bool _isDirty;
        private bool _isReadOnlyFile;
        private bool _suppressTextEvents;
        private bool _suppressThemeEvents;
        private bool _suppressFindEvents;
        private bool _suppressQuickEvents;

        private UiColorMode _colorMode;
        private SyntaxThemeKind _syntaxTheme;
        private double _editorFontSize;
        private bool _wordWrapEnabled;
        private int _lastCursorLine;
        private int _lastCursorCol;
        private int _untitledCounter;
        private string _activeSymbolName;
        private string _breadcrumbPlainText;

        private bool _isSidebarOpen;
        private SidebarPanelKind _activeSidebarPanel;
        private bool _isDockOpen;
        private bool _isFindBarOpen;
        private bool _isQuickSwitcherOpen;
        private bool _isHeaderMenuExpanded;

        private StatusBadgeKind _badgeKind;
        private string _badgeLabel;

        private readonly List<OpenEditorTab> _openTabs;
        private OpenEditorTab _activeTab;
        private readonly List<EdkModuleRowInfo> _discoveredEdkModules;
        private readonly List<string> _recentFiles;

        private readonly List<Button> _toolbarButtons;
        private readonly List<TextBlock> _edkHeaderTexts;

        // Zone 1: Compact 42px Unified Top Header + Hover-Revealed Menu Strip
        private readonly Border _topBar;
        private readonly Button _menuBtn;
        private StackPanel _headerNormalBrand;
        private StackPanel _headerActionRow;
        private readonly Menu _headerMenuStrip;
        private readonly DispatcherTimer _menuHoverCloseTimer;
        private readonly MenuItem _fileMenuItem;
        private readonly MenuItem _newFromTemplateMenuItem;
        private readonly MenuItem _recentFilesMenuItem;
        private readonly MenuItem _editMenuItem;
        private readonly MenuItem _samplesMenuItem;
        private readonly MenuItem _buildRunMenuItem;
        private readonly MenuItem _viewMenuItem;
        private readonly MenuItem _syntaxThemeMenuItem;
        private readonly TextBlock _brandTitle;
        private readonly Button _workspacePillBtn;
        private readonly TextBlock _workspacePillText;
        private readonly Border _toolbarSeparator;
        private readonly Button _runButton;
        private readonly Button _quickSwitchBtn;
        private readonly Border _themeBoxBorder;
        private readonly TextBlock _themeLabel;
        private readonly ComboBox _syntaxThemeCombo;
        private readonly Border _modeSwitchBorder;
        private readonly Button _darkModeBtn;
        private readonly Button _lightModeBtn;

        // Zone 2: 40px Left Activity Rail + Collapsible 260px Sidebar Drawer
        private readonly Grid _mainGrid;
        private ColumnDefinition _sidebarCol;
        private ColumnDefinition _vSplitCol;
        private readonly Border _railBorder;
        private readonly Button _railExplorerBtn;
        private readonly Button _railOutlineBtn;
        private readonly Button _railEdkBtn;
        private readonly Button _railTemplatesBtn;
        private readonly Button _railDockBtn;
        private readonly Button _railFindBtn;

        private readonly Border _sidebarBorder;
        private readonly Grid _sidebarGrid;
        private readonly Border _sidebarHeaderBorder;
        private readonly TextBlock _sidebarHeaderText;
        private readonly Button _sidebarRefreshBtn;
        private readonly Button _sidebarCollapseBtn;
        private readonly Grid _sidebarContentHost;
        private readonly TreeView _fileTree;
        private readonly ListBox _outlineList;
        private readonly ListBox _edkSidebarList;
        private readonly ListBox _templatesSidebarList;
        private readonly GridSplitter _vSplit;

        // Zone 3: Breathable Editor Canvas + Pill Tabs + Top-Right Status Pill + Inline Find
        private readonly Grid _rightGrid;
        private RowDefinition _dockSplitterRow;
        private RowDefinition _dockRow;
        private readonly Border _tabStripBar;
        private readonly StackPanel _openTabsPanel;
        private readonly Button _fontDecBtn;
        private readonly Button _fontIncBtn;
        private readonly Button _wrapToggleBtn;
        private readonly Border _badgeBorder;
        private readonly TextBlock _badgeText;

        private readonly Grid _editorHostGrid;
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

        private readonly Border _findBarBorder;
        private readonly TextBox _findInput;
        private readonly TextBlock _findMatchLabel;
        private readonly Button _findPrevBtn;
        private readonly Button _findNextBtn;
        private readonly Button _findCloseBtn;

        // Zone 4: Collapsible Bottom Inspector Dock + 26px Footer Strip
        private readonly GridSplitter _hSplit;
        private readonly Border _dockBorder;
        private readonly Grid _dockGrid;
        private readonly Button _clearConsoleBtn;
        private readonly Button _collapseDockBtn;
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
        private readonly StackPanel _breadcrumbPanel;
        private readonly TextBlock _statusDividerText;
        private readonly TextBlock _statusText;
        private readonly Button _footerConsoleBtn;
        private readonly Button _footerDiagBtn;
        private readonly Button _footerBytecodeBtn;
        private readonly Button _footerEdkBtn;
        private readonly Border _footerRightSep;
        private readonly TextBlock _cursorText;

        // Ctrl+P Quick Switcher Overlay
        private readonly Grid _quickOverlay;
        private readonly Border _quickCardBorder;
        private readonly TextBlock _quickTitleText;
        private readonly TextBox _quickSearchInput;
        private readonly ListBox _quickResultsList;
        private readonly TextBlock _quickHintText;

        private readonly DispatcherTimer _analyzeTimer;

        private readonly Style _flatButtonStyle;
        private readonly Style _pillButtonStyle;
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
        public Brush KeywordLegendBrush { get { return ThemeManager.GetSyntaxPalette(_syntaxTheme).Keyword; } }
        public int RecentFileCount { get { return _recentFiles.Count; } }
        public string WorkspaceRootPath { get { return _workspaceRoot; } }
        public int ActiveHighlightRunCount { get { return _highlightBlock.Inlines.Count; } }
        public int MenuCount { get { return _headerMenuStrip.Items.Count; } }
        public bool IsHeaderMenuExpanded { get { return _isHeaderMenuExpanded; } }
        public bool IsEditorSyntaxHighlighted { get { return _highlightBlock.Inlines.Count > 0; } }
        public string ConsoleText { get { return _consoleBox.Text; } }
        public string EditorText { get { return _editor.Text; } }

        public bool IsSidebarOpen { get { return _isSidebarOpen; } }
        public SidebarPanelKind ActiveSidebarPanel { get { return _activeSidebarPanel; } }
        public bool IsDockOpen { get { return _isDockOpen; } }
        public bool IsFindBarOpen { get { return _isFindBarOpen; } }
        public bool IsQuickSwitcherOpen { get { return _isQuickSwitcherOpen; } }
        public int CaretIndex { get { return _editor.CaretIndex; } }
        public string SelectedEditorText { get { return _editor.SelectedText; } }

        public EraIdeWindow(string workspaceRoot)
        {
            _workspaceRoot = string.IsNullOrEmpty(workspaceRoot)
                ? Environment.CurrentDirectory
                : System.IO.Path.GetFullPath(workspaceRoot);
            _colorMode = UiColorMode.Dark;
            _syntaxTheme = SyntaxThemeKind.EraNeon;
            _editorFontSize = EditorHelper.DefaultFontSize;
            _wordWrapEnabled = false;
            _lastCursorLine = 1;
            _lastCursorCol = 1;
            _activeSymbolName = string.Empty;
            _breadcrumbPlainText = string.Empty;

            _isSidebarOpen = true;
            _activeSidebarPanel = SidebarPanelKind.Explorer;
            _isDockOpen = false;
            _isFindBarOpen = false;
            _isQuickSwitcherOpen = false;
            _isHeaderMenuExpanded = false;

            _badgeKind = StatusBadgeKind.Ready;
            _badgeLabel = "READY";

            _openTabs = new List<OpenEditorTab>();
            _discoveredEdkModules = new List<EdkModuleRowInfo>();
            _recentFiles = new List<string>();
            _toolbarButtons = new List<Button>();
            _edkHeaderTexts = new List<TextBlock>();

            _flatButtonStyle = CreateFlatButtonStyle(6.0);
            _pillButtonStyle = CreateFlatButtonStyle(10.0);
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

            _topBar = new Border();
            _menuBtn = new Button();
            _headerMenuStrip = new Menu();
            _menuHoverCloseTimer = new DispatcherTimer();
            _menuHoverCloseTimer.Interval = TimeSpan.FromMilliseconds(320);
            _menuHoverCloseTimer.Tick += OnMenuHoverCloseTick;
            _fileMenuItem = new MenuItem();
            _newFromTemplateMenuItem = new MenuItem();
            _recentFilesMenuItem = new MenuItem();
            _editMenuItem = new MenuItem();
            _samplesMenuItem = new MenuItem();
            _buildRunMenuItem = new MenuItem();
            _viewMenuItem = new MenuItem();
            _syntaxThemeMenuItem = new MenuItem();
            _brandTitle = new TextBlock();
            _workspacePillBtn = new Button();
            _workspacePillText = new TextBlock();
            _toolbarSeparator = new Border();
            _runButton = new Button();
            _quickSwitchBtn = new Button();
            _themeBoxBorder = new Border();
            _themeLabel = new TextBlock();
            _syntaxThemeCombo = new ComboBox();
            _modeSwitchBorder = new Border();
            _darkModeBtn = new Button();
            _lightModeBtn = new Button();

            _mainGrid = new Grid();
            _railBorder = new Border();
            _railExplorerBtn = new Button();
            _railOutlineBtn = new Button();
            _railEdkBtn = new Button();
            _railTemplatesBtn = new Button();
            _railDockBtn = new Button();
            _railFindBtn = new Button();

            _sidebarBorder = new Border();
            _sidebarGrid = new Grid();
            _sidebarHeaderBorder = new Border();
            _sidebarHeaderText = new TextBlock();
            _sidebarRefreshBtn = new Button();
            _sidebarCollapseBtn = new Button();
            _sidebarContentHost = new Grid();
            _fileTree = new TreeView();
            _outlineList = new ListBox();
            _edkSidebarList = new ListBox();
            _templatesSidebarList = new ListBox();
            _vSplit = new GridSplitter();

            _rightGrid = new Grid();
            _tabStripBar = new Border();
            _openTabsPanel = new StackPanel();
            _fontDecBtn = new Button();
            _fontIncBtn = new Button();
            _wrapToggleBtn = new Button();
            _badgeBorder = new Border();
            _badgeText = new TextBlock();

            _editorHostGrid = new Grid();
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

            _findBarBorder = new Border();
            _findInput = new TextBox();
            _findMatchLabel = new TextBlock();
            _findPrevBtn = new Button();
            _findNextBtn = new Button();
            _findCloseBtn = new Button();

            _hSplit = new GridSplitter();
            _dockBorder = new Border();
            _dockGrid = new Grid();
            _clearConsoleBtn = new Button();
            _collapseDockBtn = new Button();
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
            _breadcrumbPanel = new StackPanel();
            _statusDividerText = new TextBlock();
            _statusText = new TextBlock();
            _footerConsoleBtn = new Button();
            _footerDiagBtn = new Button();
            _footerBytecodeBtn = new Button();
            _footerEdkBtn = new Button();
            _footerRightSep = new Border();
            _cursorText = new TextBlock();

            _quickOverlay = new Grid();
            _quickCardBorder = new Border();
            _quickTitleText = new TextBlock();
            _quickSearchInput = new TextBox();
            _quickResultsList = new ListBox();
            _quickHintText = new TextBlock();

            _analyzeTimer = new DispatcherTimer();
            _analyzeTimer.Interval = TimeSpan.FromMilliseconds(250);
            _analyzeTimer.Tick += OnAnalyzeTimerTick;

            BuildLayout();
            BindEvents();
            ApplyTheme();
            ApplySidebarState();
            ApplyDockState();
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

        public void SetSidebarOpen(bool open)
        {
            _isSidebarOpen = open;
            ApplySidebarState();
            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        public void ToggleSidebar()
        {
            SetSidebarOpen(!_isSidebarOpen);
        }

        public void SelectSidebarPanel(SidebarPanelKind panel)
        {
            if (_isSidebarOpen && _activeSidebarPanel == panel)
            {
                return;
            }
            _activeSidebarPanel = panel;
            _isSidebarOpen = true;
            ApplySidebarState();
            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        public void SetDockOpen(bool open)
        {
            _isDockOpen = open;
            ApplyDockState();
            UpdateFooterDockPills();
        }

        public void ToggleDock()
        {
            SetDockOpen(!_isDockOpen);
        }

        public void OpenFindBar()
        {
            _isFindBarOpen = true;
            _findBarBorder.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(_editor.SelectedText) &&
                _editor.SelectedText.IndexOf('\n') < 0 &&
                _editor.SelectedText.Length <= 80)
            {
                _suppressFindEvents = true;
                _findInput.Text = _editor.SelectedText;
                _suppressFindEvents = false;
            }
            _findInput.Focus();
            _findInput.SelectAll();
            UpdateFindMatchCountLabel(_findInput.Text);
        }

        public void CloseFindBar()
        {
            _isFindBarOpen = false;
            _findBarBorder.Visibility = Visibility.Collapsed;
            _editor.Focus();
        }

        public bool FindTextInEditor(string query)
        {
            return FindNext(query);
        }

        public bool FindNext(string query)
        {
            return FindCore(query, true);
        }

        public bool FindPrevious(string query)
        {
            return FindCore(query, false);
        }

        public void OpenQuickSwitcher()
        {
            _isQuickSwitcherOpen = true;
            _quickOverlay.Visibility = Visibility.Visible;
            _suppressQuickEvents = true;
            _quickSearchInput.Text = string.Empty;
            _suppressQuickEvents = false;
            PopulateQuickSwitcherList(string.Empty);
            _quickSearchInput.Focus();
        }

        public void CloseQuickSwitcher()
        {
            _isQuickSwitcherOpen = false;
            _quickOverlay.Visibility = Visibility.Collapsed;
            _editor.Focus();
        }

        public IList<string> SearchQuickItems(string query)
        {
            List<QuickSwitchEntry> entries = BuildQuickSwitchEntries(query);
            var results = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                results.Add(entries[i].DisplayLabel);
            }
            return results;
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
                SetDockOpen(true);
                UpdateDockTabStyles();
                UpdateFooterDockPills();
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
            UpdateWorkspacePillLabel();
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
                _statusText.Text = "Saved " + System.IO.Path.GetFileName(fullPath);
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

            // Zone 1: Unified 42px Top Header
            _topBar.Background = ui.Chrome;
            _topBar.BorderBrush = ui.Border;
            _menuBtn.Background = ui.PillSurface;
            _menuBtn.Foreground = ui.Text;
            _menuBtn.BorderBrush = ui.Border;
            _brandTitle.Foreground = ui.Text;

            _workspacePillBtn.Background = ui.PillSurface;
            _workspacePillBtn.BorderBrush = ui.Border;
            _workspacePillText.Foreground = ui.Muted;

            _toolbarSeparator.Background = ui.Border;

            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                Button btn = _toolbarButtons[i];
                btn.Background = ui.PillSurface;
                btn.Foreground = ui.Text;
                btn.BorderBrush = ui.Border;
            }

            _runButton.Background = ui.Accent;
            _runButton.Foreground = ui.AccentFg;
            _runButton.BorderBrush = ui.Accent;

            _quickSwitchBtn.Background = ui.PillSurface;
            _quickSwitchBtn.Foreground = ui.Muted;
            _quickSwitchBtn.BorderBrush = ui.Border;

            _themeBoxBorder.Background = ui.Panel;
            _themeBoxBorder.BorderBrush = ui.Border;
            _themeLabel.Foreground = ui.Muted;

            _syntaxThemeCombo.Style = ThemeManager.CreateComboBoxStyle(ui);
            Style comboItemStyle = ThemeManager.CreateComboBoxItemStyle(ui);
            _syntaxThemeCombo.ItemContainerStyle = comboItemStyle;
            _syntaxThemeCombo.Background = ui.Panel;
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

            _modeSwitchBorder.Background = ui.Panel;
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

            _headerMenuStrip.Style = ThemeManager.CreateTopMenuStyle(ui);
            _headerMenuStrip.Background = Brushes.Transparent;
            _headerMenuStrip.BorderThickness = new Thickness(0);
            _headerMenuStrip.Padding = new Thickness(0);
            ApplyMenuTreeStyles(_headerMenuStrip.Items, ui);

            // Zone 2: 40px Activity Rail + Single 260px Sidebar Drawer
            _railBorder.Background = ui.RailSurface;
            _railBorder.BorderBrush = ui.Border;
            ApplyRailButtonThemes(ui);

            _sidebarBorder.Background = ui.Panel;
            _sidebarBorder.BorderBrush = ui.Border;
            _sidebarHeaderBorder.Background = ui.Chrome;
            _sidebarHeaderBorder.BorderBrush = ui.Border;
            _sidebarHeaderText.Foreground = ui.Muted;
            _sidebarRefreshBtn.Background = ui.PillSurface;
            _sidebarRefreshBtn.Foreground = ui.Muted;
            _sidebarRefreshBtn.BorderBrush = ui.Border;
            _sidebarCollapseBtn.Background = ui.PillSurface;
            _sidebarCollapseBtn.Foreground = ui.Muted;
            _sidebarCollapseBtn.BorderBrush = ui.Border;

            ApplyControlSelectionColors(_fileTree, ui);
            ProjectTreeHelper.ApplyTreeTheme(_fileTree, ui);

            _outlineList.Background = ui.Panel;
            _outlineList.Foreground = syn.Function;
            ApplyControlSelectionColors(_outlineList, ui);
            for (int i = 0; i < _outlineList.Items.Count; i++)
            {
                var item = _outlineList.Items[i] as ListBoxItem;
                if (item != null)
                {
                    item.Foreground = syn.Function;
                }
            }

            _edkSidebarList.Background = ui.Panel;
            _edkSidebarList.Foreground = ui.Text;
            ApplyControlSelectionColors(_edkSidebarList, ui);
            RebuildEdkSidebarUi();

            _templatesSidebarList.Background = ui.Panel;
            _templatesSidebarList.Foreground = ui.Text;
            ApplyControlSelectionColors(_templatesSidebarList, ui);
            RebuildTemplatesSidebarUi();

            _vSplit.Background = ui.Border;
            _hSplit.Background = ui.Border;

            // Zone 3: Tab Strip + Status Badge + Editor + Inline Find Bar
            _tabStripBar.Background = ui.Panel;
            _tabStripBar.BorderBrush = ui.Border;
            _fontDecBtn.Background = ui.PillSurface;
            _fontDecBtn.Foreground = ui.Muted;
            _fontDecBtn.BorderBrush = ui.Border;
            _fontIncBtn.Background = ui.PillSurface;
            _fontIncBtn.Foreground = ui.Muted;
            _fontIncBtn.BorderBrush = ui.Border;
            ApplyWrapButtonTheme(ui);
            ApplyBadgeTheme(ui);
            RebuildOpenTabsUi();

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

            _findBarBorder.Background = ui.Panel;
            _findBarBorder.BorderBrush = ui.Border;
            _findInput.Background = ui.Editor;
            _findInput.Foreground = ui.Text;
            _findInput.BorderBrush = ui.Border;
            _findInput.CaretBrush = ui.Accent;
            _findMatchLabel.Foreground = ui.Muted;
            _findPrevBtn.Background = ui.PillSurface;
            _findPrevBtn.Foreground = ui.Text;
            _findPrevBtn.BorderBrush = ui.Border;
            _findNextBtn.Background = ui.PillSurface;
            _findNextBtn.Foreground = ui.Text;
            _findNextBtn.BorderBrush = ui.Border;
            _findCloseBtn.Background = ui.PillSurface;
            _findCloseBtn.Foreground = ui.Muted;
            _findCloseBtn.BorderBrush = ui.Border;

            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();

            // Zone 4: Collapsible Bottom Dock + 26px Footer Strip
            _dockBorder.Background = ui.Panel;
            _dockBorder.BorderBrush = ui.Border;
            _bottomTabs.Style = CreateDockTabControlStyle(ui);
            _bottomTabs.Background = ui.Panel;
            _bottomTabs.BorderBrush = ui.Border;
            _clearConsoleBtn.Background = ui.PillSurface;
            _clearConsoleBtn.Foreground = ui.Muted;
            _clearConsoleBtn.BorderBrush = ui.Border;
            _collapseDockBtn.Background = ui.PillSurface;
            _collapseDockBtn.Foreground = ui.Muted;
            _collapseDockBtn.BorderBrush = ui.Border;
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

            _statusBar.Background = ui.Chrome;
            _statusBar.BorderBrush = ui.Border;
            _statusDividerText.Foreground = ui.Border;
            _statusText.Foreground = ui.Muted;
            _footerRightSep.Background = ui.Border;
            _cursorText.Foreground = ui.Muted;
            RebuildBreadcrumbUi();
            UpdateFooterDockPills();
            UpdateStatusBarRight();

            // Quick Switcher Overlay
            _quickCardBorder.Background = ui.Panel;
            _quickCardBorder.BorderBrush = ui.Accent;
            _quickTitleText.Foreground = ui.Muted;
            _quickSearchInput.Background = ui.Editor;
            _quickSearchInput.Foreground = ui.Text;
            _quickSearchInput.BorderBrush = ui.Border;
            _quickSearchInput.CaretBrush = ui.Accent;
            _quickResultsList.Background = ui.Editor;
            _quickResultsList.Foreground = ui.Text;
            ApplyControlSelectionColors(_quickResultsList, ui);
            _quickHintText.Foreground = ui.Muted;
            if (_isQuickSwitcherOpen)
            {
                PopulateQuickSwitcherList(_quickSearchInput.Text);
            }
        }

        private void BuildLayout()
        {
            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) }); // Zone 1: 42px Unified Top Header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Zone 2+3+4 Workspace
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) }); // Zone 4 Footer: 26px Status + Breadcrumb + Dock Pills

            // ------------------------------------------------------------
            // ZONE 1: Single Compact 42px Unified Top Header
            // ------------------------------------------------------------
            BuildHamburgerMenu();
            _topBar.Height = 42;
            _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _topBar.Padding = new Thickness(10, 0, 10, 0);

            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Menu Button (hover to smoothly reveal top menu) + Logo + ERA UDE + Workspace Pill
            _headerNormalBrand = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _menuBtn.Content = "\u2630";
            _menuBtn.Style = _flatButtonStyle;
            _menuBtn.Width = 28;
            _menuBtn.Height = 26;
            _menuBtn.FontSize = 13;
            _menuBtn.Margin = new Thickness(0, 0, 8, 0);
            _menuBtn.BorderThickness = new Thickness(1);
            _menuBtn.Cursor = Cursors.Hand;
            _menuBtn.ToolTip = "Hover or click to reveal Menus (File, Edit, Samples & EDK, Build & Run, View)";
            _menuBtn.MouseEnter += delegate { ExpandHeaderMenu(true); };
            _menuBtn.MouseLeave += delegate { ScheduleHeaderMenuCollapse(); };
            _menuBtn.Click += delegate { ExpandHeaderMenu(!_isHeaderMenuExpanded); };

            var leftCluster = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            leftCluster.Children.Add(_menuBtn);

            ImageSource brandLogo = ProjectTreeHelper.TryLoadIconWithFallback(_workspaceRoot, "era-logo-32.png", "era-logo-16.png");
            if (brandLogo != null)
            {
                _headerNormalBrand.Children.Add(new Image
                {
                    Source = brandLogo,
                    Width = 20,
                    Height = 20,
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            _brandTitle.Text = "ERA UDE";
            _brandTitle.FontWeight = FontWeights.Bold;
            _brandTitle.FontSize = 13.5;
            _brandTitle.VerticalAlignment = VerticalAlignment.Center;
            _brandTitle.Margin = new Thickness(0, 0, 8, 0);
            _headerNormalBrand.Children.Add(_brandTitle);

            _workspacePillBtn.Style = _pillButtonStyle;
            _workspacePillBtn.BorderThickness = new Thickness(1);
            _workspacePillBtn.Padding = new Thickness(9, 3, 9, 3);
            _workspacePillBtn.Margin = new Thickness(0, 0, 10, 0);
            _workspacePillBtn.Cursor = Cursors.Hand;
            _workspacePillBtn.ToolTip = "Click to switch Workspace Folder (Ctrl+Shift+O)";
            _workspacePillBtn.Click += delegate { OpenWorkspaceFolderPrompt(); };
            _workspacePillText.FontFamily = new FontFamily("Consolas");
            _workspacePillText.FontSize = 11;
            _workspacePillText.FontWeight = FontWeights.SemiBold;
            _workspacePillBtn.Content = _workspacePillText;
            UpdateWorkspacePillLabel();
            _headerNormalBrand.Children.Add(_workspacePillBtn);
            leftCluster.Children.Add(_headerNormalBrand);

            Grid.SetColumn(leftCluster, 0);
            topGrid.Children.Add(leftCluster);

            // Center-Right Action Pills + Hover-Revealed Inline Menu Strip
            var centerHostGrid = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center
            };

            _headerActionRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            Button newDropBtn = AddToolbarButton(_headerActionRow, "New \u25BE", null);
            newDropBtn.Click += delegate { OpenToolbarDropdown(newDropBtn, BuildNewDropdownMenu()); };

            Button sampleDropBtn = AddToolbarButton(_headerActionRow, "Sample \u25BE", null);
            sampleDropBtn.Click += delegate { OpenToolbarDropdown(sampleDropBtn, BuildSampleDropdownMenu()); };

            Button openDropBtn = AddToolbarButton(_headerActionRow, "Open \u25BE", null);
            openDropBtn.Click += delegate { OpenToolbarDropdown(openDropBtn, BuildOpenDropdownMenu()); };

            Button saveDropBtn = AddToolbarButton(_headerActionRow, "Save \u25BE", null);
            saveDropBtn.Click += delegate { OpenToolbarDropdown(saveDropBtn, BuildSaveDropdownMenu()); };

            _toolbarSeparator.Width = 1;
            _toolbarSeparator.Height = 16;
            _toolbarSeparator.Margin = new Thickness(3, 0, 7, 0);
            _toolbarSeparator.VerticalAlignment = VerticalAlignment.Center;
            _headerActionRow.Children.Add(_toolbarSeparator);

            Button checkBtn = AddToolbarButton(_headerActionRow, "Check", delegate { RunAnalyze(); });
            checkBtn.ToolTip = "Check Syntax & Semantics (F7)";

            Button buildBtn = AddToolbarButton(_headerActionRow, "Build", delegate { BuildCurrentErab(); });
            buildBtn.ToolTip = "Build .erab Bytecode (Ctrl+B)";

            _runButton.Content = "\u25B6 Run (F5)";
            _runButton.Style = _flatButtonStyle;
            _runButton.FontWeight = FontWeights.SemiBold;
            _runButton.FontSize = 11.5;
            _runButton.Margin = new Thickness(0, 0, 4, 0);
            _runButton.Padding = new Thickness(10, 4, 10, 4);
            _runButton.BorderThickness = new Thickness(1);
            _runButton.Cursor = Cursors.Hand;
            _runButton.ToolTip = "Compile & Execute on EVM (F5)";
            _runButton.Click += delegate { RunCurrentProgram(); };
            _headerActionRow.Children.Add(_runButton);

            _headerMenuStrip.Visibility = Visibility.Collapsed;
            _headerMenuStrip.Opacity = 0.0;
            _headerMenuStrip.VerticalAlignment = VerticalAlignment.Center;
            _headerMenuStrip.HorizontalAlignment = HorizontalAlignment.Left;
            _headerMenuStrip.MouseEnter += delegate { _menuHoverCloseTimer.Stop(); };
            _headerMenuStrip.MouseLeave += delegate { ScheduleHeaderMenuCollapse(); };

            centerHostGrid.Children.Add(_headerActionRow);
            centerHostGrid.Children.Add(_headerMenuStrip);

            Grid.SetColumn(centerHostGrid, 1);
            topGrid.Children.Add(centerHostGrid);

            // Far-Right Utilities: Search (Ctrl+P) + Theme Combo + Dark/Light Mode Toggle
            var rightControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _quickSwitchBtn.Content = "Search (Ctrl+P)";
            _quickSwitchBtn.Style = _flatButtonStyle;
            _quickSwitchBtn.FontFamily = new FontFamily("Consolas");
            _quickSwitchBtn.FontSize = 11;
            _quickSwitchBtn.Padding = new Thickness(8, 3, 8, 3);
            _quickSwitchBtn.Margin = new Thickness(0, 0, 7, 0);
            _quickSwitchBtn.BorderThickness = new Thickness(1);
            _quickSwitchBtn.Cursor = Cursors.Hand;
            _quickSwitchBtn.ToolTip = "Quick Switcher: Files, EDK, Templates & Commands (Ctrl+P)";
            _quickSwitchBtn.Click += delegate { OpenQuickSwitcher(); };
            rightControls.Children.Add(_quickSwitchBtn);

            _themeBoxBorder.CornerRadius = new CornerRadius(6);
            _themeBoxBorder.BorderThickness = new Thickness(1);
            _themeBoxBorder.Padding = new Thickness(6, 1, 3, 1);
            _themeBoxBorder.Margin = new Thickness(0, 0, 7, 0);
            var themeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _themeLabel.Text = "Theme:";
            _themeLabel.FontSize = 11;
            _themeLabel.VerticalAlignment = VerticalAlignment.Center;
            _themeLabel.Margin = new Thickness(0, 0, 4, 0);
            themeRow.Children.Add(_themeLabel);

            _syntaxThemeCombo.Width = 116;
            _syntaxThemeCombo.FontSize = 11;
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

            _modeSwitchBorder.CornerRadius = new CornerRadius(11);
            _modeSwitchBorder.BorderThickness = new Thickness(1);
            _modeSwitchBorder.Padding = new Thickness(2);
            var modeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _darkModeBtn.Content = "Dark";
            _darkModeBtn.Style = _pillButtonStyle;
            _darkModeBtn.FontSize = 11;
            _darkModeBtn.FontWeight = FontWeights.SemiBold;
            _darkModeBtn.Padding = new Thickness(8, 2, 8, 2);
            _darkModeBtn.BorderThickness = new Thickness(0);
            _darkModeBtn.Cursor = Cursors.Hand;
            _darkModeBtn.Click += delegate { SetColorMode(UiColorMode.Dark); };

            _lightModeBtn.Content = "Light";
            _lightModeBtn.Style = _pillButtonStyle;
            _lightModeBtn.FontSize = 11;
            _lightModeBtn.FontWeight = FontWeights.SemiBold;
            _lightModeBtn.Padding = new Thickness(8, 2, 8, 2);
            _lightModeBtn.BorderThickness = new Thickness(0);
            _lightModeBtn.Cursor = Cursors.Hand;
            _lightModeBtn.Click += delegate { SetColorMode(UiColorMode.Light); };

            modeRow.Children.Add(_darkModeBtn);
            modeRow.Children.Add(_lightModeBtn);
            _modeSwitchBorder.Child = modeRow;
            rightControls.Children.Add(_modeSwitchBorder);

            Grid.SetColumn(rightControls, 2);
            topGrid.Children.Add(rightControls);

            _topBar.Child = topGrid;
            Grid.SetRow(_topBar, 0);
            rootGrid.Children.Add(_topBar);

            // ------------------------------------------------------------
            // ZONE 2: 40px Activity Rail + Single 260px Collapsible Sidebar
            // ------------------------------------------------------------
            _sidebarCol = new ColumnDefinition { Width = new GridLength(260), MinWidth = 0 };
            _vSplitCol = new ColumnDefinition { Width = new GridLength(4) };

            _mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) }); // Col 0: 40px Activity Rail
            _mainGrid.ColumnDefinitions.Add(_sidebarCol);                                        // Col 1: 260px Sidebar Drawer
            _mainGrid.ColumnDefinitions.Add(_vSplitCol);                                         // Col 2: Splitter
            _mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Col 3: Workspace

            // Activity Rail
            _railBorder.Width = 40;
            _railBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            var railDock = new DockPanel();
            railDock.LastChildFill = false;

            var railTopPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0, 6, 0, 0)
            };
            ConfigureRailButton(_railExplorerBtn, "FL", "Explorer (Project & EDK)", delegate { HandleRailPanelClick(SidebarPanelKind.Explorer); });
            ConfigureRailButton(_railOutlineBtn, "fn", "Outline (Function Symbols)", delegate { HandleRailPanelClick(SidebarPanelKind.Outline); });
            ConfigureRailButton(_railEdkBtn, "DK", "EDK v0.3.0 SDK Browser", delegate { HandleRailPanelClick(SidebarPanelKind.Edk); });
            ConfigureRailButton(_railTemplatesBtn, "TP", "Starter Templates", delegate { HandleRailPanelClick(SidebarPanelKind.Templates); });

            railTopPanel.Children.Add(_railExplorerBtn);
            railTopPanel.Children.Add(_railOutlineBtn);
            railTopPanel.Children.Add(_railEdkBtn);
            railTopPanel.Children.Add(_railTemplatesBtn);
            DockPanel.SetDock(railTopPanel, Dock.Top);
            railDock.Children.Add(railTopPanel);

            var railBottomPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0, 0, 0, 6)
            };
            ConfigureRailButton(_railFindBtn, "FD", "Find in File (Ctrl+F)", delegate { OpenFindBar(); });
            ConfigureRailButton(_railDockBtn, "TM", "Toggle Bottom Inspector Dock (Ctrl+`)", delegate { ToggleDock(); });
            railBottomPanel.Children.Add(_railFindBtn);
            railBottomPanel.Children.Add(_railDockBtn);
            DockPanel.SetDock(railBottomPanel, Dock.Bottom);
            railDock.Children.Add(railBottomPanel);

            _railBorder.Child = railDock;
            Grid.SetColumn(_railBorder, 0);
            _mainGrid.Children.Add(_railBorder);

            // Collapsible 260px Sidebar Drawer
            _sidebarBorder.BorderThickness = new Thickness(0);
            _sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _sidebarHeaderBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            _sidebarHeaderBorder.Padding = new Thickness(10, 6, 6, 6);
            var sidebarHeaderDock = new DockPanel();

            var sidebarActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            ConfigureMiniControlButton(_sidebarRefreshBtn, "Refresh", delegate { RefreshWorkspaceTree(); });
            _sidebarRefreshBtn.Margin = new Thickness(0, 0, 4, 0);
            _sidebarRefreshBtn.Padding = new Thickness(6, 1, 6, 1);
            _sidebarRefreshBtn.FontSize = 10.5;
            _sidebarRefreshBtn.ToolTip = "Refresh Explorer & EDK";

            ConfigureMiniControlButton(_sidebarCollapseBtn, "\u2039", delegate { SetSidebarOpen(false); });
            _sidebarCollapseBtn.Margin = new Thickness(0);
            _sidebarCollapseBtn.Padding = new Thickness(6, 1, 6, 1);
            _sidebarCollapseBtn.FontSize = 11.5;
            _sidebarCollapseBtn.ToolTip = "Collapse Sidebar (Ctrl+\\)";

            sidebarActions.Children.Add(_sidebarRefreshBtn);
            sidebarActions.Children.Add(_sidebarCollapseBtn);
            DockPanel.SetDock(sidebarActions, Dock.Right);
            sidebarHeaderDock.Children.Add(sidebarActions);

            _sidebarHeaderText.Text = "PROJECT & EDK EXPLORER";
            _sidebarHeaderText.FontSize = 11;
            _sidebarHeaderText.FontWeight = FontWeights.SemiBold;
            _sidebarHeaderText.VerticalAlignment = VerticalAlignment.Center;
            sidebarHeaderDock.Children.Add(_sidebarHeaderText);

            _sidebarHeaderBorder.Child = sidebarHeaderDock;
            Grid.SetRow(_sidebarHeaderBorder, 0);
            _sidebarGrid.Children.Add(_sidebarHeaderBorder);

            _fileTree.BorderThickness = new Thickness(0);
            _fileTree.Padding = new Thickness(4);
            _sidebarContentHost.Children.Add(_fileTree);

            _outlineList.BorderThickness = new Thickness(0);
            _outlineList.FontFamily = new FontFamily("Consolas");
            _outlineList.FontSize = 12;
            _outlineList.Padding = new Thickness(4);
            _sidebarContentHost.Children.Add(_outlineList);

            _edkSidebarList.BorderThickness = new Thickness(0);
            _edkSidebarList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _edkSidebarList.Padding = new Thickness(6);
            _sidebarContentHost.Children.Add(_edkSidebarList);

            _templatesSidebarList.BorderThickness = new Thickness(0);
            _templatesSidebarList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _templatesSidebarList.Padding = new Thickness(6);
            _sidebarContentHost.Children.Add(_templatesSidebarList);

            Grid.SetRow(_sidebarContentHost, 1);
            _sidebarGrid.Children.Add(_sidebarContentHost);

            _sidebarBorder.Child = _sidebarGrid;
            Grid.SetColumn(_sidebarBorder, 1);
            _mainGrid.Children.Add(_sidebarBorder);

            _vSplit.Width = 4;
            _vSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_vSplit, 2);
            _mainGrid.Children.Add(_vSplit);

            // ------------------------------------------------------------
            // ZONE 3 & 4: Right Workspace (Tab Strip + Editor + Collapsible Dock)
            // ------------------------------------------------------------
            _dockSplitterRow = new RowDefinition { Height = new GridLength(0) };
            _dockRow = new RowDefinition { Height = GridLength.Auto, MinHeight = 0 };

            _rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) }); // 36px Open File Tab Strip
            _rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Editor Canvas
            _rightGrid.RowDefinitions.Add(_dockSplitterRow); // Horizontal Splitter
            _rightGrid.RowDefinitions.Add(_dockRow);         // Collapsible Bottom Inspector Dock

            // 36px Open File Tab Strip + Controls + Top-Right Status / Reader Mode Pill
            _tabStripBar.Height = 36;
            _tabStripBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _tabStripBar.Padding = new Thickness(8, 0, 10, 0);
            var tabStripDock = new DockPanel();

            var editorControlsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            ConfigureMiniControlButton(_fontDecBtn, "A-", delegate { DecreaseFontSize(); });
            ConfigureMiniControlButton(_fontIncBtn, "A+", delegate { IncreaseFontSize(); });
            ConfigureMiniControlButton(_wrapToggleBtn, "Wrap: Off", delegate { ToggleWordWrap(); });
            editorControlsPanel.Children.Add(_fontDecBtn);
            editorControlsPanel.Children.Add(_fontIncBtn);
            editorControlsPanel.Children.Add(_wrapToggleBtn);

            _badgeBorder.CornerRadius = new CornerRadius(10);
            _badgeBorder.Padding = new Thickness(9, 2, 9, 2);
            _badgeBorder.Margin = new Thickness(8, 0, 0, 0);
            _badgeBorder.VerticalAlignment = VerticalAlignment.Center;
            _badgeText.Text = "READY";
            _badgeText.FontFamily = new FontFamily("Consolas");
            _badgeText.FontSize = 11;
            _badgeText.FontWeight = FontWeights.SemiBold;
            _badgeText.VerticalAlignment = VerticalAlignment.Center;
            _badgeBorder.Child = _badgeText;
            editorControlsPanel.Children.Add(_badgeBorder);

            DockPanel.SetDock(editorControlsPanel, Dock.Right);
            tabStripDock.Children.Add(editorControlsPanel);

            var tabsScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _openTabsPanel.Orientation = Orientation.Horizontal;
            _openTabsPanel.VerticalAlignment = VerticalAlignment.Center;
            tabsScroll.Content = _openTabsPanel;
            tabStripDock.Children.Add(tabsScroll);

            _tabStripBar.Child = tabStripDock;
            Grid.SetRow(_tabStripBar, 0);
            _rightGrid.Children.Add(_tabStripBar);

            // Editor + Gutter + Syntax Overlay + Active Line Band + Floating Inline Find Strip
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

            _activeLineCanvas.ClipToBounds = true;
            _activeLineCanvas.IsHitTestVisible = false;
            _activeLineBand.BorderThickness = new Thickness(2, 0, 0, 0);
            _activeLineBand.IsHitTestVisible = false;
            _activeLineBand.Height = _editorFontSize + 4.0;
            Canvas.SetLeft(_activeLineBand, 0.0);
            Canvas.SetTop(_activeLineBand, 10.0);
            _activeLineCanvas.Children.Add(_activeLineBand);
            _editorStageGrid.Children.Add(_activeLineCanvas);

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

            _editorHostGrid.Children.Add(_editorContainer);

            // Collapsible Inline Find Bar (Ctrl+F) anchored top-right of editor
            _findBarBorder.CornerRadius = new CornerRadius(8);
            _findBarBorder.BorderThickness = new Thickness(1);
            _findBarBorder.Padding = new Thickness(8, 5, 8, 5);
            _findBarBorder.Margin = new Thickness(0, 10, 22, 0);
            _findBarBorder.HorizontalAlignment = HorizontalAlignment.Right;
            _findBarBorder.VerticalAlignment = VerticalAlignment.Top;
            _findBarBorder.Visibility = Visibility.Collapsed;
            Panel.SetZIndex(_findBarBorder, 12);

            var findRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _findInput.Width = 170;
            _findInput.FontFamily = new FontFamily("Consolas");
            _findInput.FontSize = 12;
            _findInput.Padding = new Thickness(6, 3, 6, 3);
            _findInput.BorderThickness = new Thickness(1);
            _findInput.VerticalContentAlignment = VerticalAlignment.Center;
            findRow.Children.Add(_findInput);

            _findMatchLabel.FontFamily = new FontFamily("Consolas");
            _findMatchLabel.FontSize = 11;
            _findMatchLabel.Margin = new Thickness(7, 0, 4, 0);
            _findMatchLabel.VerticalAlignment = VerticalAlignment.Center;
            _findMatchLabel.MinWidth = 44;
            findRow.Children.Add(_findMatchLabel);

            ConfigureMiniControlButton(_findPrevBtn, "Prev", delegate { FindPrevious(_findInput.Text); });
            ConfigureMiniControlButton(_findNextBtn, "Next", delegate { FindNext(_findInput.Text); });
            ConfigureMiniControlButton(_findCloseBtn, "\u00D7", delegate { CloseFindBar(); });
            findRow.Children.Add(_findPrevBtn);
            findRow.Children.Add(_findNextBtn);
            findRow.Children.Add(_findCloseBtn);

            _findBarBorder.Child = findRow;
            _editorHostGrid.Children.Add(_findBarBorder);

            Grid.SetRow(_editorHostGrid, 1);
            _rightGrid.Children.Add(_editorHostGrid);

            _hSplit.Height = 4;
            _hSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(_hSplit, 2);
            _rightGrid.Children.Add(_hSplit);

            // Collapsible Bottom Inspector Dock (4 Tabs: Output Console, Diagnostics, .erab Bytecode, EDK Modules)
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

            var dockHeaderButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 10, 0)
            };
            Panel.SetZIndex(dockHeaderButtons, 2);

            ConfigureMiniControlButton(_clearConsoleBtn, "Clear Console", delegate { ClearConsole(); });
            _clearConsoleBtn.Margin = new Thickness(0, 0, 6, 0);
            ConfigureMiniControlButton(_collapseDockBtn, "Hide \u00D7", delegate { SetDockOpen(false); });
            _collapseDockBtn.Margin = new Thickness(0);
            _collapseDockBtn.ToolTip = "Collapse Inspector Dock (Ctrl+`)";
            dockHeaderButtons.Children.Add(_clearConsoleBtn);
            dockHeaderButtons.Children.Add(_collapseDockBtn);

            _dockGrid.Children.Add(_bottomTabs);
            _dockGrid.Children.Add(dockHeaderButtons);

            _dockBorder.Child = _dockGrid;
            Grid.SetRow(_dockBorder, 3);
            _rightGrid.Children.Add(_dockBorder);

            Grid.SetColumn(_rightGrid, 3);
            _mainGrid.Children.Add(_rightGrid);

            Grid.SetRow(_mainGrid, 1);
            rootGrid.Children.Add(_mainGrid);

            // ------------------------------------------------------------
            // ZONE 4 FOOTER: Crisp 26px Bottom Footer Strip
            // ------------------------------------------------------------
            _statusBar.Height = 26;
            _statusBar.BorderThickness = new Thickness(0, 1, 0, 0);
            _statusBar.Padding = new Thickness(10, 0, 10, 0);
            var statusDock = new DockPanel();

            var footerRight = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            ConfigureFooterDockPill(_footerConsoleBtn, "Console", delegate { ToggleOrSelectDockTab(0); });
            ConfigureFooterDockPill(_footerDiagBtn, "Diagnostics (0)", delegate { ToggleOrSelectDockTab(1); });
            ConfigureFooterDockPill(_footerBytecodeBtn, ".erab", delegate { ToggleOrSelectDockTab(2); });
            ConfigureFooterDockPill(_footerEdkBtn, "EDK", delegate { ToggleOrSelectDockTab(3); });

            footerRight.Children.Add(_footerConsoleBtn);
            footerRight.Children.Add(_footerDiagBtn);
            footerRight.Children.Add(_footerBytecodeBtn);
            footerRight.Children.Add(_footerEdkBtn);

            _footerRightSep.Width = 1;
            _footerRightSep.Height = 13;
            _footerRightSep.Margin = new Thickness(6, 0, 8, 0);
            _footerRightSep.VerticalAlignment = VerticalAlignment.Center;
            footerRight.Children.Add(_footerRightSep);

            _cursorText.FontFamily = new FontFamily("Consolas");
            _cursorText.FontSize = 11;
            _cursorText.VerticalAlignment = VerticalAlignment.Center;
            footerRight.Children.Add(_cursorText);

            DockPanel.SetDock(footerRight, Dock.Right);
            statusDock.Children.Add(footerRight);

            var footerLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _breadcrumbPanel.Orientation = Orientation.Horizontal;
            _breadcrumbPanel.VerticalAlignment = VerticalAlignment.Center;
            footerLeft.Children.Add(_breadcrumbPanel);

            _statusDividerText.Text = "  \u2022  ";
            _statusDividerText.FontFamily = new FontFamily("Consolas");
            _statusDividerText.FontSize = 11;
            _statusDividerText.VerticalAlignment = VerticalAlignment.Center;
            footerLeft.Children.Add(_statusDividerText);

            _statusText.Text = "Ready \u2022 EDK 0.3.0";
            _statusText.FontFamily = new FontFamily("Consolas");
            _statusText.FontSize = 11;
            _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            footerLeft.Children.Add(_statusText);

            statusDock.Children.Add(footerLeft);

            _statusBar.Child = statusDock;
            Grid.SetRow(_statusBar, 2);
            rootGrid.Children.Add(_statusBar);

            // ------------------------------------------------------------
            // Ctrl+P Quick Switcher Overlay
            // ------------------------------------------------------------
            BuildQuickSwitcherOverlay();
            Grid.SetRowSpan(_quickOverlay, 3);
            Panel.SetZIndex(_quickOverlay, 50);
            rootGrid.Children.Add(_quickOverlay);

            Content = rootGrid;
        }

        private void BuildQuickSwitcherOverlay()
        {
            _quickOverlay.Visibility = Visibility.Collapsed;
            _quickOverlay.Background = new SolidColorBrush(Color.FromArgb(120, 6, 9, 15));
            _quickOverlay.MouseDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.Source == _quickOverlay)
                {
                    CloseQuickSwitcher();
                }
            };

            _quickCardBorder.Width = 540;
            _quickCardBorder.MaxHeight = 390;
            _quickCardBorder.CornerRadius = new CornerRadius(10);
            _quickCardBorder.BorderThickness = new Thickness(1);
            _quickCardBorder.Padding = new Thickness(12);
            _quickCardBorder.HorizontalAlignment = HorizontalAlignment.Center;
            _quickCardBorder.VerticalAlignment = VerticalAlignment.Top;
            _quickCardBorder.Margin = new Thickness(0, 64, 0, 0);

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _quickTitleText.Text = "QUICK SWITCHER (Ctrl+P)";
            _quickTitleText.FontSize = 11;
            _quickTitleText.FontWeight = FontWeights.SemiBold;
            _quickTitleText.Margin = new Thickness(2, 0, 0, 6);
            Grid.SetRow(_quickTitleText, 0);
            cardGrid.Children.Add(_quickTitleText);

            _quickSearchInput.FontFamily = new FontFamily("Consolas");
            _quickSearchInput.FontSize = 13;
            _quickSearchInput.Padding = new Thickness(8, 6, 8, 6);
            _quickSearchInput.BorderThickness = new Thickness(1);
            _quickSearchInput.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(_quickSearchInput, 1);
            cardGrid.Children.Add(_quickSearchInput);

            _quickResultsList.BorderThickness = new Thickness(0);
            _quickResultsList.MaxHeight = 250;
            _quickResultsList.FontFamily = new FontFamily("Consolas");
            _quickResultsList.FontSize = 12;
            _quickResultsList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(_quickResultsList, 2);
            cardGrid.Children.Add(_quickResultsList);

            _quickHintText.Text = "Enter to open / run  \u2022  Esc to close";
            _quickHintText.FontSize = 11;
            _quickHintText.Margin = new Thickness(2, 8, 0, 0);
            Grid.SetRow(_quickHintText, 3);
            cardGrid.Children.Add(_quickHintText);

            _quickCardBorder.Child = cardGrid;
            _quickOverlay.Children.Add(_quickCardBorder);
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
            _editor.PreviewKeyDown += OnEditorPreviewKeyDown;
            _editor.PreviewTextInput += OnEditorPreviewTextInput;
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
            _bottomTabs.SelectionChanged += delegate
            {
                UpdateDockTabStyles();
                UpdateFooterDockPills();
            };
            _fileTree.SelectedItemChanged += OnFileTreeSelected;
            _outlineList.SelectionChanged += OnOutlineSelected;
            _edkSidebarList.SelectionChanged += OnEdkSidebarSelected;
            _templatesSidebarList.SelectionChanged += OnTemplateSidebarSelected;
            _diagnosticsList.SelectionChanged += OnDiagnosticSelected;
            _edkModulesList.SelectionChanged += OnEdkModuleSelected;

            _findInput.TextChanged += delegate
            {
                if (_suppressFindEvents)
                {
                    return;
                }
                UpdateFindMatchCountLabel(_findInput.Text);
                if (!string.IsNullOrEmpty(_findInput.Text))
                {
                    FindCore(_findInput.Text, true);
                }
            };
            _findInput.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    bool backward = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                    FindCore(_findInput.Text, !backward);
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseFindBar();
                }
            };

            _quickSearchInput.TextChanged += delegate
            {
                if (_suppressQuickEvents)
                {
                    return;
                }
                PopulateQuickSwitcherList(_quickSearchInput.Text);
            };
            _quickSearchInput.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Down)
                {
                    e.Handled = true;
                    if (_quickResultsList.Items.Count > 0)
                    {
                        int next = Math.Min(_quickResultsList.Items.Count - 1, _quickResultsList.SelectedIndex + 1);
                        _quickResultsList.SelectedIndex = next;
                        _quickResultsList.ScrollIntoView(_quickResultsList.SelectedItem);
                    }
                }
                else if (e.Key == Key.Up)
                {
                    e.Handled = true;
                    if (_quickResultsList.Items.Count > 0)
                    {
                        int prev = Math.Max(0, _quickResultsList.SelectedIndex - 1);
                        _quickResultsList.SelectedIndex = prev;
                        _quickResultsList.ScrollIntoView(_quickResultsList.SelectedItem);
                    }
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    ExecuteSelectedQuickItem();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseQuickSwitcher();
                }
            };
            _quickResultsList.MouseDoubleClick += delegate { ExecuteSelectedQuickItem(); };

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
            bool altOnly = mods == ModifierKeys.Alt;

            if (e.Key == Key.Escape)
            {
                if (_isHeaderMenuExpanded)
                {
                    e.Handled = true;
                    ExpandHeaderMenu(false);
                    return;
                }
                if (_isQuickSwitcherOpen)
                {
                    e.Handled = true;
                    CloseQuickSwitcher();
                    return;
                }
                if (_isFindBarOpen)
                {
                    e.Handled = true;
                    CloseFindBar();
                    return;
                }
            }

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
            else if (e.Key == Key.F && ctrlOnly)
            {
                e.Handled = true;
                OpenFindBar();
            }
            else if (e.Key == Key.P && ctrlOnly)
            {
                e.Handled = true;
                if (_isQuickSwitcherOpen)
                {
                    CloseQuickSwitcher();
                }
                else
                {
                    OpenQuickSwitcher();
                }
            }
            else if (e.Key == Key.OemPipe && ctrlOnly)
            {
                e.Handled = true;
                ToggleSidebar();
            }
            else if ((e.Key == Key.Oem3 && ctrlOnly) || (e.Key == Key.C && altOnly))
            {
                e.Handled = true;
                ToggleDock();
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
            if (_isFindBarOpen)
            {
                UpdateFindMatchCountLabel(_findInput.Text);
            }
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

        private void OnEdkSidebarSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _edkSidebarList.SelectedItem as ListBoxItem;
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

        private void OnTemplateSidebarSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _templatesSidebarList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var tmpl = item.Tag as StarterTemplate;
            if (tmpl != null)
            {
                LoadTemplateById(tmpl.Id);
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

        private void HandleRailPanelClick(SidebarPanelKind panel)
        {
            if (_isSidebarOpen && _activeSidebarPanel == panel)
            {
                SetSidebarOpen(false);
                return;
            }
            _activeSidebarPanel = panel;
            _isSidebarOpen = true;
            ApplySidebarState();
            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ApplySidebarState()
        {
            if (_isSidebarOpen)
            {
                _sidebarCol.Width = new GridLength(260);
                _sidebarCol.MinWidth = 200;
                _vSplitCol.Width = new GridLength(4);
                _sidebarBorder.Visibility = Visibility.Visible;
                _vSplit.Visibility = Visibility.Visible;
            }
            else
            {
                _sidebarCol.MinWidth = 0;
                _sidebarCol.Width = new GridLength(0);
                _vSplitCol.Width = new GridLength(0);
                _sidebarBorder.Visibility = Visibility.Collapsed;
                _vSplit.Visibility = Visibility.Collapsed;
            }

            _fileTree.Visibility = _activeSidebarPanel == SidebarPanelKind.Explorer ? Visibility.Visible : Visibility.Collapsed;
            _outlineList.Visibility = _activeSidebarPanel == SidebarPanelKind.Outline ? Visibility.Visible : Visibility.Collapsed;
            _edkSidebarList.Visibility = _activeSidebarPanel == SidebarPanelKind.Edk ? Visibility.Visible : Visibility.Collapsed;
            _templatesSidebarList.Visibility = _activeSidebarPanel == SidebarPanelKind.Templates ? Visibility.Visible : Visibility.Collapsed;

            bool showRefresh = _activeSidebarPanel == SidebarPanelKind.Explorer || _activeSidebarPanel == SidebarPanelKind.Edk;
            _sidebarRefreshBtn.Visibility = showRefresh ? Visibility.Visible : Visibility.Collapsed;

            switch (_activeSidebarPanel)
            {
                case SidebarPanelKind.Outline:
                    _sidebarHeaderText.Text = "FUNCTIONS OUTLINE";
                    break;
                case SidebarPanelKind.Edk:
                    _sidebarHeaderText.Text = "EDK v0.3.0 SDK";
                    break;
                case SidebarPanelKind.Templates:
                    _sidebarHeaderText.Text = "STARTER TEMPLATES";
                    break;
                case SidebarPanelKind.Explorer:
                default:
                    _sidebarHeaderText.Text = "PROJECT & EDK EXPLORER";
                    break;
            }
        }

        private void ApplyDockState()
        {
            if (_isDockOpen)
            {
                _dockSplitterRow.Height = new GridLength(4);
                _dockRow.MinHeight = 120;
                _dockRow.Height = new GridLength(200);
                _hSplit.Visibility = Visibility.Visible;
                _dockBorder.Visibility = Visibility.Visible;
            }
            else
            {
                _dockSplitterRow.Height = new GridLength(0);
                _dockRow.MinHeight = 0;
                _dockRow.Height = GridLength.Auto;
                _hSplit.Visibility = Visibility.Collapsed;
                _dockBorder.Visibility = Visibility.Collapsed;
            }
            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ToggleOrSelectDockTab(int tabIndex)
        {
            if (_isDockOpen && _bottomTabs.SelectedIndex == tabIndex)
            {
                SetDockOpen(false);
                return;
            }
            SelectDockTab(tabIndex);
        }

        private void ApplyRailButtonThemes(UiPalette ui)
        {
            Style railStyle = ThemeManager.CreateRailButtonStyle(ui);
            StylePillRailButton(_railExplorerBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Explorer);
            StylePillRailButton(_railOutlineBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Outline);
            StylePillRailButton(_railEdkBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Edk);
            StylePillRailButton(_railTemplatesBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Templates);
            StylePillRailButton(_railFindBtn, railStyle, ui, _isFindBarOpen);
            StylePillRailButton(_railDockBtn, railStyle, ui, _isDockOpen);
        }

        private static void StylePillRailButton(Button btn, Style railStyle, UiPalette ui, bool isActive)
        {
            btn.Style = railStyle;
            btn.Background = isActive ? ui.AccentSoft : Brushes.Transparent;
            btn.Foreground = isActive ? ui.Accent : ui.Muted;
            btn.BorderBrush = isActive ? ui.Accent : Brushes.Transparent;
            btn.BorderThickness = new Thickness(isActive ? 1 : 0);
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
            RebuildEdkSidebarUi();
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

        private void RebuildEdkSidebarUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _edkSidebarList.Items.Clear();
            if (_discoveredEdkModules.Count == 0)
            {
                _edkSidebarList.Items.Add(new ListBoxItem
                {
                    Content = "No EDK modules discovered.",
                    Foreground = ui.Muted,
                    IsEnabled = false
                });
                return;
            }

            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo info = _discoveredEdkModules[i];
                var card = new Border
                {
                    Background = ui.Chrome,
                    BorderBrush = ui.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };

                var stack = new StackPanel();
                var topRow = new DockPanel();
                var roPill = new Border
                {
                    Background = ui.OrangeSoft,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 1, 5, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                roPill.Child = new TextBlock
                {
                    Text = "[RO]",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ui.Orange
                };
                DockPanel.SetDock(roPill, Dock.Right);
                topRow.Children.Add(roPill);

                topRow.Children.Add(new TextBlock
                {
                    Text = info.ModuleName,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = syn.Type,
                    VerticalAlignment = VerticalAlignment.Center
                });
                stack.Children.Add(topRow);

                stack.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(info.FilesSummary) ? "EDK module" : info.FilesSummary,
                    FontSize = 11,
                    Foreground = ui.Muted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });

                card.Child = stack;
                _edkSidebarList.Items.Add(new ListBoxItem
                {
                    Content = card,
                    Tag = info,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Cursor = Cursors.Hand
                });
            }
        }

        private void RebuildTemplatesSidebarUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _templatesSidebarList.Items.Clear();
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                var card = new Border
                {
                    Background = ui.Chrome,
                    BorderBrush = ui.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };

                var stack = new StackPanel();
                var topRow = new DockPanel();
                var catPill = new Border
                {
                    Background = ui.AccentSoft,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 1, 5, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                catPill.Child = new TextBlock
                {
                    Text = tmpl.Category,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ui.Accent
                };
                DockPanel.SetDock(catPill, Dock.Right);
                topRow.Children.Add(catPill);

                topRow.Children.Add(new TextBlock
                {
                    Text = tmpl.DisplayName,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ui.Text,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                stack.Children.Add(topRow);

                stack.Children.Add(new TextBlock
                {
                    Text = tmpl.SuggestedFileName,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10.5,
                    Foreground = syn.Function,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                if (!string.IsNullOrEmpty(tmpl.Description))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = tmpl.Description,
                        FontSize = 10.5,
                        Foreground = ui.Muted,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                card.Child = stack;
                _templatesSidebarList.Items.Add(new ListBoxItem
                {
                    Content = card,
                    Tag = tmpl,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Cursor = Cursors.Hand
                });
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
                    _statusText.Text = "Reader Mode (EDK): " + title;
                }
                else
                {
                    RecordRecentFilePath(fullPath);
                    _statusText.Text = "Opened " + title;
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
            Style pillTabStyle = ThemeManager.CreatePillTabButtonStyle(ui);
            _openTabsPanel.Children.Clear();

            for (int i = 0; i < _openTabs.Count; i++)
            {
                OpenEditorTab tab = _openTabs[i];
                bool isActive = (tab == _activeTab);

                var tabBorder = new Border
                {
                    Background = isActive ? ui.Editor : ui.PillSurface,
                    BorderBrush = isActive ? ui.Accent : ui.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };

                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var selectBtn = new Button
                {
                    Style = pillTabStyle,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(9, 4, (_openTabs.Count > 1 ? 4 : 9), 4),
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
                        Width = 6,
                        Height = 6,
                        Fill = ui.Orange,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                string tabLabel = tab.IsReadOnly ? (tab.Title + " [RO]") : tab.Title;
                labelRow.Children.Add(new TextBlock
                {
                    Text = tabLabel,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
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
                        Style = pillTabStyle,
                        Background = Brushes.Transparent,
                        Foreground = ui.Muted,
                        BorderThickness = new Thickness(0),
                        FontSize = 11.5,
                        Padding = new Thickness(3, 2, 7, 2),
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
                        FontSize = 11,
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
                    FontSize = 11,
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
                _statusText.Text = "Inspected .erab: " + System.IO.Path.GetFileName(erabPath);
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

            string diagHeader = string.Format(
                CultureInfo.InvariantCulture,
                "Diagnostics ({0})",
                res.Diagnostics.Count);
            _diagnosticsTab.Header = diagHeader;
            _footerDiagBtn.Content = diagHeader;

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

            if (res.Diagnostics.Count > 0)
            {
                SetDockOpen(true);
            }

            RebuildBreadcrumbUi();
            UpdateFooterDockPills();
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
                _footerDiagBtn.Content = "Diagnostics (0)";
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
                _statusText.Text = "Compiled to " + System.IO.Path.GetFileName(res.OutputErabPath) + " \u2022 EDK 0.3.0";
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

        private void UpdateWorkspacePillLabel()
        {
            string trimmed = string.IsNullOrEmpty(_workspaceRoot)
                ? string.Empty
                : _workspaceRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            string name = string.IsNullOrEmpty(trimmed) ? "workspace" : System.IO.Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(name))
            {
                name = trimmed;
            }
            _workspacePillText.Text = name;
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
                _wrapToggleBtn.Background = ui.PillSurface;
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

        private void UpdateFooterDockPills()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            StyleFooterDockPill(_footerConsoleBtn, ui, _isDockOpen && _bottomTabs.SelectedIndex == 0);
            StyleFooterDockPill(_footerDiagBtn, ui, _isDockOpen && _bottomTabs.SelectedIndex == 1);
            StyleFooterDockPill(_footerBytecodeBtn, ui, _isDockOpen && _bottomTabs.SelectedIndex == 2);
            StyleFooterDockPill(_footerEdkBtn, ui, _isDockOpen && _bottomTabs.SelectedIndex == 3);
        }

        private static void StyleFooterDockPill(Button btn, UiPalette ui, bool active)
        {
            btn.Background = active ? ui.AccentSoft : ui.PillSurface;
            btn.Foreground = active ? ui.Accent : ui.Muted;
            btn.BorderBrush = active ? ui.Accent : ui.Border;
        }

        private void UpdateStatusBarRight()
        {
            _cursorText.Text = EditorHelper.FormatStatusRight(
                _lastCursorLine,
                _lastCursorCol,
                _syntaxTheme,
                _colorMode);
        }

        private bool FindCore(string query, bool forward)
        {
            if (string.IsNullOrEmpty(query))
            {
                _findMatchLabel.Text = string.Empty;
                return false;
            }

            if (!string.Equals(_findInput.Text, query, StringComparison.Ordinal))
            {
                _suppressFindEvents = true;
                _findInput.Text = query;
                _suppressFindEvents = false;
            }

            string text = _editor.Text ?? string.Empty;
            if (text.Length == 0)
            {
                _findMatchLabel.Text = "No match";
                return false;
            }

            int matchIdx = -1;
            if (forward)
            {
                int start = _editor.CaretIndex;
                if (string.Equals(_editor.SelectedText, query, StringComparison.OrdinalIgnoreCase))
                {
                    start = _editor.SelectionStart + _editor.SelectionLength;
                }
                if (start < 0 || start > text.Length)
                {
                    start = 0;
                }

                matchIdx = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (matchIdx < 0 && start > 0)
                {
                    matchIdx = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
                }
            }
            else
            {
                int start = _editor.SelectionStart - 1;
                if (start < 0)
                {
                    start = text.Length - 1;
                }
                matchIdx = text.LastIndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (matchIdx < 0)
                {
                    matchIdx = text.LastIndexOf(query, text.Length - 1, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (matchIdx < 0)
            {
                _findMatchLabel.Text = "No match";
                return false;
            }

            _editor.Focus();
            _editor.CaretIndex = matchIdx;
            _editor.Select(matchIdx, query.Length);

            int line;
            int col;
            EditorHelper.GetLineColumn(text, matchIdx, out line, out col);
            _lastCursorLine = line;
            _lastCursorCol = col;
            _editor.ScrollToLine(Math.Max(0, line - 1));
            UpdateStatusBarRight();
            UpdateActiveLineBand();
            UpdateFindMatchCountLabel(query, matchIdx);
            return true;
        }

        private void UpdateFindMatchCountLabel(string query)
        {
            UpdateFindMatchCountLabel(query, -1);
        }

        private void UpdateFindMatchCountLabel(string query, int currentOffset)
        {
            if (string.IsNullOrEmpty(query))
            {
                _findMatchLabel.Text = string.Empty;
                return;
            }
            string text = _editor.Text ?? string.Empty;
            int total = 0;
            int activeOrdinal = 0;
            int pos = 0;
            while (pos <= text.Length - query.Length)
            {
                int found = text.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    break;
                }
                total++;
                if (found == currentOffset)
                {
                    activeOrdinal = total;
                }
                pos = found + Math.Max(1, query.Length);
            }

            if (total == 0)
            {
                _findMatchLabel.Text = "No match";
            }
            else if (activeOrdinal > 0)
            {
                _findMatchLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0}/{1}", activeOrdinal, total);
            }
            else
            {
                _findMatchLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0} found", total);
            }
        }

        private void PopulateQuickSwitcherList(string query)
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);
            _quickResultsList.Items.Clear();

            List<QuickSwitchEntry> entries = BuildQuickSwitchEntries(query);
            for (int i = 0; i < entries.Count; i++)
            {
                QuickSwitchEntry entry = entries[i];
                var row = new DockPanel { Margin = new Thickness(4, 3, 4, 3) };
                var tagBorder = new Border
                {
                    Background = ui.PillSurface,
                    BorderBrush = ui.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                tagBorder.Child = new TextBlock
                {
                    Text = entry.Category,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = entry.Kind == QuickItemKind.EdkFile ? ui.Orange : syn.Type
                };
                DockPanel.SetDock(tagBorder, Dock.Left);
                row.Children.Add(tagBorder);

                if (!string.IsNullOrEmpty(entry.Detail))
                {
                    var detailText = new TextBlock
                    {
                        Text = entry.Detail,
                        FontSize = 11,
                        Foreground = ui.Muted,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    DockPanel.SetDock(detailText, Dock.Right);
                    row.Children.Add(detailText);
                }

                row.Children.Add(new TextBlock
                {
                    Text = entry.Title,
                    FontSize = 12,
                    Foreground = ui.Text,
                    VerticalAlignment = VerticalAlignment.Center
                });

                _quickResultsList.Items.Add(new ListBoxItem
                {
                    Content = row,
                    Tag = entry,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                });
            }

            if (_quickResultsList.Items.Count > 0)
            {
                _quickResultsList.SelectedIndex = 0;
            }
        }

        private List<QuickSwitchEntry> BuildQuickSwitchEntries(string query)
        {
            string q = (query ?? string.Empty).Trim();
            var all = new List<QuickSwitchEntry>();

            // 1. Workspace files
            if (!string.IsNullOrEmpty(_workspaceRoot) && Directory.Exists(_workspaceRoot))
            {
                try
                {
                    WorkspaceEntry ws = EraWorkspaceService.ScanWorkspace(_workspaceRoot);
                    CollectWorkspaceQuickEntries(ws, all, 80);
                }
                catch (Exception)
                {
                    // Ignore transient scan failures during quick search
                }
            }

            // 2. Discovered EDK modules & files
            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo mod = _discoveredEdkModules[i];
                if (mod.Entry == null)
                {
                    continue;
                }
                for (int f = 0; f < mod.Entry.Children.Count; f++)
                {
                    WorkspaceEntry fileEntry = mod.Entry.Children[f];
                    if (fileEntry.IsDirectory)
                    {
                        continue;
                    }
                    all.Add(new QuickSwitchEntry
                    {
                        Kind = QuickItemKind.EdkFile,
                        Category = "EDK",
                        Title = mod.ModuleName + " / " + fileEntry.Name,
                        Detail = "[RO]",
                        TargetPath = fileEntry.FullPath,
                        IsReadOnly = true,
                        DisplayLabel = "[EDK] " + mod.ModuleName + " — " + fileEntry.Name
                    });
                }
            }

            // 3. Enterprise Starter Templates
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                all.Add(new QuickSwitchEntry
                {
                    Kind = QuickItemKind.Template,
                    Category = "Template",
                    Title = tmpl.DisplayName,
                    Detail = tmpl.SuggestedFileName,
                    TemplateId = tmpl.Id,
                    DisplayLabel = "[Template] " + tmpl.DisplayName + " (" + tmpl.SuggestedFileName + ")"
                });
            }

            // 4. IDE Commands
            AddQuickCommand(all, "Run Program", "F5", "run");
            AddQuickCommand(all, "Build .erab Bytecode", "Ctrl+B", "build");
            AddQuickCommand(all, "Check Syntax & Semantics", "F7", "check");
            AddQuickCommand(all, "Toggle Sidebar", "Ctrl+\\", "toggle_sidebar");
            AddQuickCommand(all, "Toggle Bottom Dock", "Ctrl+`", "toggle_dock");
            AddQuickCommand(all, "Find in File", "Ctrl+F", "find");
            AddQuickCommand(all, "Toggle Dark / Light Mode", "Theme", "toggle_mode");

            if (q.Length == 0)
            {
                return all;
            }

            var filtered = new List<QuickSwitchEntry>();
            for (int i = 0; i < all.Count; i++)
            {
                QuickSwitchEntry entry = all[i];
                if (entry.DisplayLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    entry.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    entry.Category.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!string.IsNullOrEmpty(entry.TemplateId) && entry.TemplateId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    filtered.Add(entry);
                }
            }
            return filtered;
        }

        private static void CollectWorkspaceQuickEntries(WorkspaceEntry node, List<QuickSwitchEntry> target, int maxFiles)
        {
            if (node == null || target.Count >= maxFiles)
            {
                return;
            }
            if (!node.IsDirectory && File.Exists(node.FullPath))
            {
                string rel = string.IsNullOrEmpty(node.RelativePath) ? node.Name : node.RelativePath;
                target.Add(new QuickSwitchEntry
                {
                    Kind = QuickItemKind.WorkspaceFile,
                    Category = "File",
                    Title = rel,
                    Detail = node.IsReadOnly ? "[RO]" : "Workspace",
                    TargetPath = node.FullPath,
                    IsReadOnly = node.IsReadOnly,
                    DisplayLabel = "[File] " + rel
                });
                return;
            }
            for (int i = 0; i < node.Children.Count && target.Count < maxFiles; i++)
            {
                CollectWorkspaceQuickEntries(node.Children[i], target, maxFiles);
            }
        }

        private static void AddQuickCommand(List<QuickSwitchEntry> list, string title, string detail, string commandId)
        {
            list.Add(new QuickSwitchEntry
            {
                Kind = QuickItemKind.Command,
                Category = "Command",
                Title = title,
                Detail = detail,
                CommandId = commandId,
                DisplayLabel = "[Command] " + title + " (" + detail + ")"
            });
        }

        private void ExecuteSelectedQuickItem()
        {
            var item = _quickResultsList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var entry = item.Tag as QuickSwitchEntry;
            if (entry == null)
            {
                return;
            }
            CloseQuickSwitcher();

            switch (entry.Kind)
            {
                case QuickItemKind.WorkspaceFile:
                    if (string.Equals(System.IO.Path.GetExtension(entry.TargetPath), ".erab", StringComparison.OrdinalIgnoreCase))
                    {
                        InspectErabFile(entry.TargetPath);
                    }
                    else
                    {
                        LoadFile(entry.TargetPath, entry.IsReadOnly);
                    }
                    break;
                case QuickItemKind.EdkFile:
                    LoadFile(entry.TargetPath, true);
                    break;
                case QuickItemKind.Template:
                    LoadTemplateById(entry.TemplateId);
                    break;
                case QuickItemKind.Command:
                    ExecuteQuickCommand(entry.CommandId);
                    break;
            }
        }

        private void ExecuteQuickCommand(string commandId)
        {
            if (string.Equals(commandId, "run", StringComparison.Ordinal))
            {
                RunCurrentProgram();
            }
            else if (string.Equals(commandId, "build", StringComparison.Ordinal))
            {
                BuildCurrentErab();
            }
            else if (string.Equals(commandId, "check", StringComparison.Ordinal))
            {
                RunAnalyze();
            }
            else if (string.Equals(commandId, "toggle_sidebar", StringComparison.Ordinal))
            {
                ToggleSidebar();
            }
            else if (string.Equals(commandId, "toggle_dock", StringComparison.Ordinal))
            {
                ToggleDock();
            }
            else if (string.Equals(commandId, "find", StringComparison.Ordinal))
            {
                OpenFindBar();
            }
            else if (string.Equals(commandId, "toggle_mode", StringComparison.Ordinal))
            {
                SetColorMode(_colorMode == UiColorMode.Dark ? UiColorMode.Light : UiColorMode.Dark);
            }
        }

        private void BuildHamburgerMenu()
        {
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
            _editMenuItem.Items.Add(CreateMenuAction("Find in File...", "Ctrl+F", delegate { OpenFindBar(); }));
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
            _viewMenuItem.Items.Add(CreateMenuAction("Quick Switcher...", "Ctrl+P", delegate { OpenQuickSwitcher(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Toggle Sidebar", "Ctrl+\\", delegate { ToggleSidebar(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Toggle Bottom Dock", "Ctrl+`", delegate { ToggleDock(); }));
            _viewMenuItem.Items.Add(new Separator());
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

            _headerMenuStrip.Items.Add(_fileMenuItem);
            _headerMenuStrip.Items.Add(_editMenuItem);
            _headerMenuStrip.Items.Add(_samplesMenuItem);
            _headerMenuStrip.Items.Add(_buildRunMenuItem);
            _headerMenuStrip.Items.Add(_viewMenuItem);

            AttachTopMenuHoverBehavior(_fileMenuItem);
            AttachTopMenuHoverBehavior(_editMenuItem);
            AttachTopMenuHoverBehavior(_samplesMenuItem);
            AttachTopMenuHoverBehavior(_buildRunMenuItem);
            AttachTopMenuHoverBehavior(_viewMenuItem);
        }

        private void AttachTopMenuHoverBehavior(MenuItem topItem)
        {
            if (topItem == null)
            {
                return;
            }
            topItem.MouseEnter += delegate
            {
                _menuHoverCloseTimer.Stop();
                if (_isHeaderMenuExpanded)
                {
                    CloseOtherTopMenus(topItem);
                    topItem.IsSubmenuOpen = true;
                }
            };
            topItem.SubmenuOpened += delegate
            {
                _menuHoverCloseTimer.Stop();
            };
            topItem.SubmenuClosed += delegate
            {
                ScheduleHeaderMenuCollapse();
            };
        }

        private void CloseOtherTopMenus(MenuItem activeItem)
        {
            for (int i = 0; i < _headerMenuStrip.Items.Count; i++)
            {
                var other = _headerMenuStrip.Items[i] as MenuItem;
                if (other != null && other != activeItem && other.IsSubmenuOpen)
                {
                    other.IsSubmenuOpen = false;
                }
            }
        }

        private bool IsAnyTopMenuSubmenuOpen()
        {
            for (int i = 0; i < _headerMenuStrip.Items.Count; i++)
            {
                var mi = _headerMenuStrip.Items[i] as MenuItem;
                if (mi != null && (mi.IsSubmenuOpen || mi.IsMouseOver))
                {
                    return true;
                }
            }
            return false;
        }

        public void ExpandHeaderMenu(bool expanded)
        {
            _menuHoverCloseTimer.Stop();
            if (_isHeaderMenuExpanded == expanded)
            {
                return;
            }
            _isHeaderMenuExpanded = expanded;

            if (expanded)
            {
                if (_headerNormalBrand != null)
                {
                    _headerNormalBrand.Visibility = Visibility.Collapsed;
                }
                if (_headerActionRow != null)
                {
                    _headerActionRow.Visibility = Visibility.Collapsed;
                }
                _headerMenuStrip.Visibility = Visibility.Visible;
                var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
                _headerMenuStrip.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            }
            else
            {
                CloseOtherTopMenus(null);
                _headerMenuStrip.BeginAnimation(UIElement.OpacityProperty, null);
                _headerMenuStrip.Opacity = 0.0;
                _headerMenuStrip.Visibility = Visibility.Collapsed;
                if (_headerNormalBrand != null)
                {
                    _headerNormalBrand.Visibility = Visibility.Visible;
                }
                if (_headerActionRow != null)
                {
                    _headerActionRow.Visibility = Visibility.Visible;
                }
            }
        }

        private void ScheduleHeaderMenuCollapse()
        {
            if (!_isHeaderMenuExpanded)
            {
                return;
            }
            _menuHoverCloseTimer.Stop();
            _menuHoverCloseTimer.Start();
        }

        private void OnMenuHoverCloseTick(object sender, EventArgs e)
        {
            _menuHoverCloseTimer.Stop();
            if (!_isHeaderMenuExpanded)
            {
                return;
            }
            if (_menuBtn.IsMouseOver || _headerMenuStrip.IsMouseOver || IsAnyTopMenuSubmenuOpen())
            {
                return;
            }
            ExpandHeaderMenu(false);
        }

        public void HandleEnterInEditor()
        {
            if (_editor.IsReadOnly)
            {
                return;
            }
            EditorEditResult res = EditorHelper.ComputeEnterEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
            }
        }

        public void HandleTabInEditor(bool unindent)
        {
            if (_editor.IsReadOnly)
            {
                return;
            }
            EditorEditResult res = EditorHelper.ComputeTabEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength,
                unindent);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
            }
        }

        public bool HandleTypedBraceInEditor(char ch)
        {
            if (_editor.IsReadOnly)
            {
                return false;
            }
            EditorEditResult res = EditorHelper.ComputeBraceInputEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength,
                ch);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
                return true;
            }
            return false;
        }

        private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_editor.IsReadOnly)
            {
                return;
            }

            ModifierKeys mods = Keyboard.Modifiers;
            if (e.Key == Key.Return && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.None)
            {
                e.Handled = true;
                HandleEnterInEditor();
                return;
            }
            if (e.Key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.None)
            {
                e.Handled = true;
                bool unindent = (mods & ModifierKeys.Shift) == ModifierKeys.Shift;
                HandleTabInEditor(unindent);
                return;
            }
            if (e.Key == Key.Back && mods == ModifierKeys.None)
            {
                EditorEditResult pairDel = EditorHelper.ComputePairBackspaceEdit(
                    _editor.Text,
                    _editor.SelectionStart,
                    _editor.SelectionLength);
                if (pairDel.Handled)
                {
                    e.Handled = true;
                    ApplyEditorEditResult(pairDel);
                }
            }
        }

        private void OnEditorPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (_editor.IsReadOnly || string.IsNullOrEmpty(e.Text) || e.Text.Length != 1)
            {
                return;
            }
            char ch = e.Text[0];
            if (ch == '{' || ch == '}')
            {
                if (HandleTypedBraceInEditor(ch))
                {
                    e.Handled = true;
                }
            }
        }

        private void ApplyEditorEditResult(EditorEditResult res)
        {
            _suppressTextEvents = true;
            _editor.Text = res.Text;
            int safeCaret = Math.Max(0, Math.Min(res.CaretIndex, _editor.Text.Length));
            _editor.SelectionLength = 0;
            _editor.CaretIndex = safeCaret;
            _suppressTextEvents = false;

            _isDirty = true;
            if (_activeTab != null)
            {
                _activeTab.IsDirty = true;
                _activeTab.Content = _editor.Text ?? string.Empty;
                _activeTab.CaretIndex = safeCaret;
            }
            EditorHelper.GetLineColumn(_editor.Text, safeCaret, out _lastCursorLine, out _lastCursorCol);
            UpdateStatusBarRight();
            UpdateFileHeader();
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            _analyzeTimer.Stop();
            _analyzeTimer.Start();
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

        private MenuItem CreateMenuAction(string header, string gestureText, RoutedEventHandler onClick)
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
                item.Click += delegate(object sender, RoutedEventArgs e)
                {
                    if (_isHeaderMenuExpanded)
                    {
                        ExpandHeaderMenu(false);
                    }
                    onClick(sender, e);
                };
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
                }
            }
        }

        private Button AddToolbarButton(Panel panel, string text, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Style = _flatButtonStyle,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(8, 3, 8, 3),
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

        private static void ConfigureRailButton(Button btn, string badgeText, string tooltip, RoutedEventHandler onClick)
        {
            btn.Content = badgeText;
            btn.Width = 30;
            btn.Height = 30;
            btn.Margin = new Thickness(4, 2, 4, 4);
            btn.Padding = new Thickness(0);
            btn.FontFamily = new FontFamily("Consolas");
            btn.FontSize = 11;
            btn.FontWeight = FontWeights.SemiBold;
            btn.ToolTip = tooltip;
            btn.Cursor = Cursors.Hand;
            btn.Click += onClick;
        }

        private void ConfigureFooterDockPill(Button btn, string label, RoutedEventHandler onClick)
        {
            btn.Content = label;
            btn.Style = _pillButtonStyle;
            btn.FontFamily = new FontFamily("Consolas");
            btn.FontSize = 10.5;
            btn.Margin = new Thickness(3, 0, 0, 0);
            btn.Padding = new Thickness(7, 1, 7, 1);
            btn.BorderThickness = new Thickness(1);
            btn.Cursor = Cursors.Hand;
            btn.Click += onClick;
        }

        private void ConfigureMiniControlButton(Button btn, string text, RoutedEventHandler onClick)
        {
            btn.Content = text;
            btn.Style = _flatButtonStyle;
            btn.FontFamily = new FontFamily("Consolas");
            btn.FontSize = 11;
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
            headerBorder.SetValue(Border.PaddingProperty, new Thickness(6, 0, 175, 0));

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
