using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AIChatHelper.Core.Controls;
using AIChatHelper.Core.Helper;
using AIChatHelper.Models;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using AppThemeMode = AIChatHelper.Models.ThemeMode;

namespace AIChatHelper.Views;

public partial class MainWindow : Window
{
	private const string SignInWarningHelpText =
		"未サインインの可能性があります。サインインするまで使用しないでください。";

	/// <summary>
	/// 左ペイン内のチャット内容をどの方向で表示するかを表します。
	/// </summary>
	private enum LeftPaneContentDisplayMode
	{
		Tab,
		VerticalSplit,
		HorizontalSplit
	}

	/// <summary>
	/// 設定画面を閉じた後に行うサインイン判定の種類を表します。
	/// </summary>
	private enum SignInWarningReloadAction
	{
		None,
		RequestCurrentCycle,
		BeginDisplayCycle
	}

	public static readonly DependencyProperty ActiveChatCommandTargetProperty =
		DependencyProperty.Register(
			nameof(ActiveChatCommandTarget),
			typeof(object),
			typeof(MainWindow),
			new PropertyMetadata(null));

	private readonly Core.Factory.IWindowFactory? _windowFactory;
	private readonly Core.Services.ISettingsService? _settingsService;
	private readonly Core.Services.IServiceSignInDetector? _serviceSignInDetector;
	private readonly List<ChatSite> _chatSites = new();
	private readonly Dictionary<string, int> _tabNameCounts = new(StringComparer.OrdinalIgnoreCase);
	private readonly List<ChatTabViewState> _chatTabStates = new();
	private readonly Dictionary<TabItem, ChatTabViewState> _chatTabStatesByItem = new();
	private readonly Dictionary<CoreWebView2, ChatTabViewState> _chatTabStatesByCoreWebView = new();
	private readonly DispatcherTimer _uiStateSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
	private Grid? _mainGrid;
	private AvalonTextEditor? _avalonEditor;
	private ViewModels.MainWindowViewModel? _mainViewModel;
	private ChatTabViewState? _activeChatTabState;
	private LeftPaneContentDisplayMode _leftPaneContentDisplayMode = LeftPaneContentDisplayMode.Tab;
	private bool _isUpdatingSelection;
	private bool _suppressUiStateSave = true;
	private bool _isSettingsWindowOpen;
	private bool _restoreWindowPosition;
	private bool _saveAndRestoreTabUrls;
	private bool _alwaysRestoreInitialTabs;
	private bool _isSystemThemeEventSubscribed;
	private SignInWarningSettings _signInWarningSettings = new();
	private long _signInWarningSettingsGeneration;
	private bool _isSignInWarningDialogOpen;
	private bool _isExternalReactivationPending;
	private bool _isClosing;

	public object? ActiveChatCommandTarget
	{
		get => GetValue(ActiveChatCommandTargetProperty);
		private set => SetValue(ActiveChatCommandTargetProperty, value);
	}

	private sealed class ChatTabViewState
	{
		public ChatTabViewState(
			ChatSite site,
			string displayName,
			TabItem tabItem,
			Grid contentElement,
			WebView2 webView,
			string currentUrl)
		{
			Site = site;
			DisplayName = displayName;
			TabItem = tabItem;
			ContentElement = contentElement;
			WebView = webView;
			CurrentUrl = currentUrl;
		}

		public ChatSite Site { get; }
		public string DisplayName { get; }
		public TabItem TabItem { get; }
		public Grid ContentElement { get; }
		public WebView2 WebView { get; }
		public string CurrentUrl { get; set; }
		public bool IsNavigationInProgress { get; set; }
		public long NavigationGeneration { get; set; }
		public long LastCompletedNavigationGeneration { get; set; } = -1;
		public ulong? ActiveNavigationId { get; set; }
		public long DisplayCycleGeneration { get; set; }
		public long LastWarnedDisplayCycleGeneration { get; set; } = -1;
		public ServiceSignInStatus LastKnownSignInStatus { get; set; } = ServiceSignInStatus.Unknown;
		public long SignInCheckRequestGeneration { get; set; }
		public CancellationTokenSource? SignInCheckCancellationTokenSource { get; set; }

		/// <summary>
		/// 初期表示前の一時的な about:blank 以外を通知済みかどうかを取得または設定します。
		/// </summary>
		public bool HasObservedNonTransientSource { get; set; }
		public Border? TabHeaderWarningBorder { get; set; }
		public PackIcon? TabHeaderWarningIcon { get; set; }
		public Button? TabCloseButton { get; set; }
		public Border? SplitPaneBorder { get; set; }
		public ContentControl? SplitContentHost { get; set; }
		public PackIcon? SplitWarningIcon { get; set; }
		public Button? SplitCloseButton { get; set; }
	}

	public MainWindow()
	{
		InitializeComponent();
		_uiStateSaveTimer.Tick += UiStateSaveTimer_Tick;
		SizeChanged += MainWindow_SizeOrPositionChanged;
		LocationChanged += MainWindow_LocationChanged;
		StateChanged += MainWindow_StateChanged;
		Activated += MainWindow_Activated;
		Deactivated += MainWindow_Deactivated;
	}

	public MainWindow(Core.Factory.IWindowFactory windowFactory,
					ViewModels.MainWindowViewModel viewModel,
					Core.Services.ISettingsService settingsService,
					Core.Services.IServiceSignInDetector serviceSignInDetector)
		: this()
	{
		DataContext = viewModel;
		_windowFactory = windowFactory;
		_settingsService = settingsService;
		_serviceSignInDetector = serviceSignInDetector;
		_mainViewModel = viewModel;

		// メインのGridを参照として保持
		_mainGrid = (Grid)Content;

		var config = settingsService.Load();
		var uiState = config.Config.UiState;
		_restoreWindowPosition = uiState.RestoreWindowPosition;
		_saveAndRestoreTabUrls = config.Config.TabRestoreSettings.SaveAndRestoreTabUrls;
		_alwaysRestoreInitialTabs = config.Config.TabRestoreSettings.AlwaysRestoreInitialTabs;
		_signInWarningSettings = config.Config.SignInWarningSettings;
		RestoreWindowPlacement(uiState);

		// 保存モードと実効テーマを分離し、System の場合は Windows の現在値を適用する。
		viewModel.SelectedThemeMode = uiState.IsDarkTheme.ToThemeMode();
		ApplySelectedThemeMode(useLightFallback: true);
		viewModel.ThemeModeChanged += MainViewModel_ThemeModeChanged;
		viewModel.UiStateChanged += MainViewModel_UiStateChanged;
		SubscribeToSystemThemeChanges();

		TabControlMain.PreviewKeyDown += TabControlMain_PreviewKeyDown;
		UpdateTabDisplayModeButton();

		_chatSites.AddRange(config.ChatSites);
		ChatSiteComboBox.ItemsSource = _chatSites;
		AddChatTabButton.IsEnabled = _chatSites.Count > 0;
		if (_chatSites.Count > 0)
		{
			ChatSiteComboBox.SelectedIndex = 0;
		}

		RestoreLeftPaneTabs(uiState, _chatSites);

		// AvalonEditorの参照を取得
		_avalonEditor = FindName("AvalonEditor") as AvalonTextEditor;

		// 初期テーマ決定時には未生成だったエディタへ、現在の実効テーマを適用する。
		_avalonEditor?.ApplyTheme(viewModel.IsDarkTheme);

		// ウィンドウがロードされた後に履歴ビューを最下部にスクロール
		Loaded += MainWindow_Loaded;
		_suppressUiStateSave = false;
	}

	private void ChatSiteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		AddChatTabButton.IsEnabled = ChatSiteComboBox.SelectedItem is ChatSite;
	}

	private void AddChatTabButton_Click(object sender, RoutedEventArgs e)
	{
		if (ChatSiteComboBox.SelectedItem is ChatSite site)
		{
			CreateChatTab(site, selectTab: true);
		}
	}

	private void ToggleTabDisplayModeButton_Click(object sender, RoutedEventArgs e)
	{
		_leftPaneContentDisplayMode = _leftPaneContentDisplayMode switch
		{
			LeftPaneContentDisplayMode.Tab => LeftPaneContentDisplayMode.VerticalSplit,
			LeftPaneContentDisplayMode.VerticalSplit => LeftPaneContentDisplayMode.HorizontalSplit,
			_ => LeftPaneContentDisplayMode.Tab
		};
		ApplyLeftPaneDisplayMode();
	}

	/// <summary>
	/// 登録サイトからチャットタブを作成し、必要に応じて検証済みの保存 URL から表示を開始します。
	/// </summary>
	/// <param name="site">タブの登録元となるチャットサイト。</param>
	/// <param name="selectTab">作成したタブを選択する場合は <see langword="true"/>。</param>
	/// <param name="displayNameOverride">復元するタブ表示名。</param>
	/// <param name="restoredUrl">前回表示していた復元候補 URL。</param>
	/// <returns>作成したタブ状態。作成できない場合は <see langword="null"/>。</returns>
	private ChatTabViewState? CreateChatTab(
		ChatSite site,
		bool selectTab,
		string? displayNameOverride = null,
		string? restoredUrl = null)
	{
		if (!TryCreateSiteUri(site, out var registeredUri))
		{
			MessageBox.Show(
				"選択したチャットサイトのURLが不正です。",
				"タブ追加エラー",
				MessageBoxButton.OK,
				MessageBoxImage.Warning);
			return null;
		}

		var launchUri = registeredUri;
		if (_saveAndRestoreTabUrls &&
			!_alwaysRestoreInitialTabs &&
			ChatTabUrlPolicy.TryGetRestorableUri(site, restoredUrl, out var validatedRestoredUri))
		{
			launchUri = validatedRestoredUri;
		}

		WebView2 browser;
		try
		{
			browser = new WebView2();
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"WebView2生成エラー: {ex.GetType().Name}");
			ShowChatTabCreationError();
			return null;
		}

		browser.PreviewKeyDown += WebView_PreviewKeyDown;
		browser.GotFocus += WebView_GotFocus;
		browser.CoreWebView2InitializationCompleted += WebView_CoreWebView2InitializationCompleted;

		var grid = new Grid();
		grid.Children.Add(browser);

		var displayName = string.IsNullOrWhiteSpace(displayNameOverride)
			? GetNextTabDisplayName(site)
			: RegisterRestoredTabDisplayName(site, displayNameOverride);
		var item = new TabItem
		{
			Content = grid,
			Tag = site
		};
		item.Header = CreateTabHeader(
			item,
			displayName,
			out var tabHeaderWarningBorder,
			out var tabHeaderWarningIcon,
			out var tabCloseButton);

		var tabState = new ChatTabViewState(
			site,
			displayName,
			item,
			grid,
			browser,
			launchUri.AbsoluteUri)
		{
			TabHeaderWarningBorder = tabHeaderWarningBorder,
			TabHeaderWarningIcon = tabHeaderWarningIcon,
			TabCloseButton = tabCloseButton
		};
		_chatTabStates.Add(tabState);
		_chatTabStatesByItem[item] = tabState;
		UpdateSignInWarningVisualState(tabState);

		TabControlMain.Items.Add(item);
		try
		{
			// TabState を登録してから遷移を開始し、初期化完了イベントで確実に対応付けられるようにする。
			browser.Source = launchUri;
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"WebView2初期URL設定エラー: {ex.GetType().Name}");
			DisposeChatTab(item);
			TabControlMain.Items.Remove(item);
			ShowChatTabCreationError();
			return null;
		}
		if (_activeChatTabState == null || selectTab)
		{
			SetActiveChatTab(tabState);
		}

		if (_leftPaneContentDisplayMode != LeftPaneContentDisplayMode.Tab)
		{
			ApplyLeftPaneDisplayMode();
		}

		RequestDebouncedUiStateSave();
		return tabState;
	}

	private static void ShowChatTabCreationError()
	{
		MessageBox.Show(
			"WebView2 のチャットタブを作成できませんでした。",
			"タブ追加エラー",
			MessageBoxButton.OK,
			MessageBoxImage.Error);
	}

	/// <summary>
	/// 保存設定の優先順位に従って、起動時の左ペインチャットタブを復元します。
	/// </summary>
	private void RestoreLeftPaneTabs(UiStateSettings? uiState, IReadOnlyList<ChatSite> chatSites)
	{
		if (_alwaysRestoreInitialTabs)
		{
			SelectFirstChatTabOrClear(CreateInitialChatTabs(chatSites));
			return;
		}

		var restoredTabCount = 0;
		if (uiState?.LeftPaneTabs is { Count: > 0 } savedTabs)
		{
			foreach (var savedTab in savedTabs)
			{
				var site = ChatTabUrlPolicy.FindMatchingSite(savedTab, chatSites);
				if (site == null)
				{
					continue;
				}

				if (CreateChatTab(
						site,
						selectTab: false,
						displayNameOverride: savedTab.DisplayName,
						restoredUrl: savedTab.CurrentUrl) != null)
				{
					restoredTabCount++;
				}
			}
		}

		if (restoredTabCount == 0)
		{
			SelectFirstChatTabOrClear(CreateInitialChatTabs(chatSites));
			return;
		}

		var activeIndex = Math.Clamp(uiState?.ActiveLeftTabIndex ?? 0, 0, _chatTabStates.Count - 1);
		SetActiveChatTab(_chatTabStates[activeIndex]);
	}

	/// <summary>
	/// 登録順に各チャットサイトの初期タブを作成します。
	/// </summary>
	/// <param name="chatSites">初期タブとして開くチャットサイト。</param>
	/// <returns>作成に成功したタブ数。</returns>
	private int CreateInitialChatTabs(IReadOnlyList<ChatSite> chatSites)
	{
		var createdCount = 0;
		foreach (var site in chatSites)
		{
			if (CreateChatTab(site, selectTab: false) != null)
			{
				createdCount++;
			}
		}

		return createdCount;
	}

	/// <summary>
	/// 初期タブの作成結果に応じて、先頭タブまたは選択なしを設定します。
	/// </summary>
	/// <param name="createdCount">作成に成功した初期タブ数。</param>
	private void SelectFirstChatTabOrClear(int createdCount)
	{
		SetActiveChatTab(createdCount > 0 ? _chatTabStates.FirstOrDefault() : null);
	}

	private void RestoreWindowPlacement(UiStateSettings? uiState)
	{
		if (uiState == null)
		{
			return;
		}

		if (IsValidWindowDimension(uiState.WindowWidth))
		{
			Width = Math.Max(MinWidth, uiState.WindowWidth!.Value);
		}

		if (IsValidWindowDimension(uiState.WindowHeight))
		{
			Height = Math.Max(MinHeight, uiState.WindowHeight!.Value);
		}

		if (!uiState.RestoreWindowPosition ||
			!IsFinite(uiState.WindowLeft) ||
			!IsFinite(uiState.WindowTop))
		{
			return;
		}

		var left = uiState.WindowLeft!.Value;
		var top = uiState.WindowTop!.Value;
		if (!IsWindowPositionVisible(left, top, Width, Height))
		{
			return;
		}

		WindowStartupLocation = WindowStartupLocation.Manual;
		Left = left;
		Top = top;
	}

	private static bool IsWindowPositionVisible(double left, double top, double width, double height)
	{
		var screenBounds = new Rect(
			SystemParameters.VirtualScreenLeft,
			SystemParameters.VirtualScreenTop,
			SystemParameters.VirtualScreenWidth,
			SystemParameters.VirtualScreenHeight);
		var windowBounds = new Rect(left, top, Math.Max(100, width), Math.Max(100, height));

		return screenBounds.IntersectsWith(windowBounds);
	}

	private static bool TryCreateSiteUri(ChatSite site, out Uri uri)
	{
		uri = null!;
		return !string.IsNullOrWhiteSpace(site.Url)
			&& Uri.TryCreate(site.Url, UriKind.Absolute, out uri!);
	}

	private string GetNextTabDisplayName(ChatSite site)
	{
		var baseName = GetTabBaseName(site);
		var nextCount = _tabNameCounts.TryGetValue(baseName, out var currentCount)
			? currentCount + 1
			: 1;
		_tabNameCounts[baseName] = nextCount;

		return nextCount == 1 ? baseName : $"{baseName} ({nextCount})";
	}

	private string RegisterRestoredTabDisplayName(ChatSite site, string displayName)
	{
		var baseName = GetTabBaseName(site);
		var restoredDisplayName = displayName.Trim();
		var restoredCount = GetRestoredDisplayNameCount(baseName, restoredDisplayName);
		if (_tabNameCounts.TryGetValue(baseName, out var currentCount))
		{
			_tabNameCounts[baseName] = Math.Max(currentCount, restoredCount);
		}
		else
		{
			_tabNameCounts[baseName] = restoredCount;
		}

		return restoredDisplayName;
	}

	private static string GetTabBaseName(ChatSite site)
	{
		return string.IsNullOrWhiteSpace(site.Name) ? "無題" : site.Name.Trim();
	}

	private static int GetRestoredDisplayNameCount(string baseName, string displayName)
	{
		if (string.Equals(baseName, displayName, StringComparison.OrdinalIgnoreCase))
		{
			return 1;
		}

		var prefix = baseName + " (";
		if (displayName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
			displayName.EndsWith(")", StringComparison.Ordinal) &&
			int.TryParse(displayName[prefix.Length..^1], out var parsedCount) &&
			parsedCount > 0)
		{
			return parsedCount;
		}

		return 1;
	}

	private FrameworkElement CreateTabHeader(
		TabItem tabItem,
		string displayName,
		out Border warningBorder,
		out PackIcon warningIcon,
		out Button closeButton)
	{
		var panel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};

		warningIcon = new PackIcon
		{
			Kind = PackIconKind.Alert,
			Width = 16,
			Height = 16,
			Margin = new Thickness(0, 0, 4, 0),
			VerticalAlignment = VerticalAlignment.Center,
			Visibility = Visibility.Hidden
		};

		var textBlock = new TextBlock
		{
			Text = displayName,
			TextTrimming = TextTrimming.CharacterEllipsis,
			MaxWidth = 150,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0, 0, 4, 0)
		};

		closeButton = new Button
		{
			Width = 22,
			Height = 22,
			Padding = new Thickness(0),
			Focusable = false,
			ToolTip = "タブを閉じる",
			Tag = tabItem,
			Content = new PackIcon
			{
				Kind = PackIconKind.Close,
				Width = 14,
				Height = 14
			}
		};

		if (TryFindResource("MaterialDesignIconButton") is Style closeButtonStyle)
		{
			closeButton.Style = closeButtonStyle;
		}
		closeButton.PreviewMouseLeftButtonDown += CloseTabButton_PreviewMouseLeftButtonDown;
		closeButton.Click += CloseTabButton_Click;

		panel.Children.Add(warningIcon);
		panel.Children.Add(textBlock);
		panel.Children.Add(closeButton);

		warningBorder = new Border
		{
			BorderThickness = new Thickness(0),
			Child = panel
		};
		return warningBorder;
	}

	private void CloseTabButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
	{
		e.Handled = true;
		if (sender is Button { Tag: TabItem tabItem })
		{
			CloseChatTab(tabItem);
		}
	}

	private void CloseTabButton_Click(object sender, RoutedEventArgs e)
	{
		e.Handled = true;
		if (sender is Button { Tag: TabItem tabItem })
		{
			CloseChatTab(tabItem);
		}
	}

	private void CloseChatTab(TabItem tabItem)
	{
		var closedIndex = TabControlMain.Items.IndexOf(tabItem);
		if (closedIndex < 0)
		{
			return;
		}

		var wasSelected = ReferenceEquals(TabControlMain.SelectedItem, tabItem);
		var wasActive = _chatTabStatesByItem.TryGetValue(tabItem, out var closingState)
			&& ReferenceEquals(_activeChatTabState, closingState);
		DisposeChatTab(tabItem);
		TabControlMain.Items.Remove(tabItem);

		if (TabControlMain.Items.Count == 0)
		{
			SetActiveChatTab(null);
			ApplyLeftPaneDisplayMode();
			return;
		}

		if (wasSelected || wasActive || _activeChatTabState == null)
		{
			var nextIndex = Math.Min(closedIndex, TabControlMain.Items.Count - 1);
			if (TabControlMain.Items[nextIndex] is TabItem nextTabItem &&
				_chatTabStatesByItem.TryGetValue(nextTabItem, out var nextState))
			{
				SetActiveChatTab(nextState);
			}
		}

		ApplyLeftPaneDisplayMode();
		RequestDebouncedUiStateSave();
	}

	private void DisposeChatTab(TabItem tabItem)
	{
		if (!_chatTabStatesByItem.TryGetValue(tabItem, out var tabState))
		{
			DisposeLegacyChatTab(tabItem);
			return;
		}

		DetachTabHeaderEvents(tabState);
		DetachSplitPane(tabState);
		InvalidateSignInCheck(tabState);

		if (ReferenceEquals(tabItem.Content, tabState.ContentElement))
		{
			tabItem.Content = null;
		}
		DetachContentElement(tabState.ContentElement);

		foreach (var webView in tabState.ContentElement.Children.OfType<WebView2>().ToList())
		{
			DetachAndDisposeWebView(tabState.ContentElement, webView);
		}

		_chatTabStatesByItem.Remove(tabItem);
		_chatTabStates.Remove(tabState);

		if (ReferenceEquals(_activeChatTabState, tabState))
		{
			_activeChatTabState = null;
			ActiveChatCommandTarget = null;
		}
	}

	private void DisposeLegacyChatTab(TabItem tabItem)
	{
		DetachTabHeaderEvents(tabItem);

		if (tabItem.Content is not Grid grid)
		{
			return;
		}

		foreach (var webView in grid.Children.OfType<WebView2>().ToList())
		{
			DetachAndDisposeWebView(grid, webView);
		}
	}

	private void DetachTabHeaderEvents(TabItem tabItem)
	{
		if (tabItem.Header is Panel headerPanel)
		{
			foreach (var closeButton in headerPanel.Children.OfType<Button>())
			{
				closeButton.PreviewMouseLeftButtonDown -= CloseTabButton_PreviewMouseLeftButtonDown;
				closeButton.Click -= CloseTabButton_Click;
				closeButton.Tag = null;
			}
		}
	}

	/// <summary>
	/// 管理対象タブのヘッダーイベントと保持参照を解除します。
	/// </summary>
	private void DetachTabHeaderEvents(ChatTabViewState tabState)
	{
		if (tabState.TabCloseButton != null)
		{
			tabState.TabCloseButton.PreviewMouseLeftButtonDown -= CloseTabButton_PreviewMouseLeftButtonDown;
			tabState.TabCloseButton.Click -= CloseTabButton_Click;
			tabState.TabCloseButton.Tag = null;
		}

		tabState.TabHeaderWarningBorder = null;
		tabState.TabHeaderWarningIcon = null;
		tabState.TabCloseButton = null;
	}

	private void DetachAndDisposeWebView(Grid ownerGrid, WebView2 webView)
	{
		if (webView.CoreWebView2 is { } coreWebView)
		{
			coreWebView.SourceChanged -= CoreWebView2_SourceChanged;
			coreWebView.NavigationStarting -= CoreWebView2_NavigationStarting;
			coreWebView.NavigationCompleted -= CoreWebView2_NavigationCompleted;
			_chatTabStatesByCoreWebView.Remove(coreWebView);
		}

		webView.PreviewKeyDown -= WebView_PreviewKeyDown;
		webView.GotFocus -= WebView_GotFocus;
		webView.CoreWebView2InitializationCompleted -= WebView_CoreWebView2InitializationCompleted;
		ownerGrid.Children.Remove(webView);
		try
		{
			webView.Dispose();
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"WebView2破棄エラー: {ex.GetType().Name}");
		}
	}

	private void WebView_CoreWebView2InitializationCompleted(object? sender, CoreWebView2InitializationCompletedEventArgs e)
	{
		if (sender is not WebView2 webView)
		{
			return;
		}

		if (!e.IsSuccess)
		{
			Debug.WriteLine($"WebView2初期化エラー: {e.InitializationException?.GetType().Name ?? "Unknown"}");
			MessageBox.Show(
				"WebView2の初期化に失敗したため、タブを閉じます。",
				"タブ追加エラー",
				MessageBoxButton.OK,
				MessageBoxImage.Error);

			var failedTab = FindTabItemForWebView(webView);
			if (failedTab != null)
			{
				CloseChatTab(failedTab);
			}
			return;
		}

		if (webView.CoreWebView2 == null)
		{
			return;
		}

		var tabState = FindTabStateForWebView(webView);
		if (tabState != null)
		{
			// 名前付きハンドラーを使い、タブ破棄時に確実に解除できるようにする。
			webView.CoreWebView2.SourceChanged -= CoreWebView2_SourceChanged;
			webView.CoreWebView2.NavigationStarting -= CoreWebView2_NavigationStarting;
			webView.CoreWebView2.NavigationCompleted -= CoreWebView2_NavigationCompleted;
			_chatTabStatesByCoreWebView[webView.CoreWebView2] = tabState;
			webView.CoreWebView2.SourceChanged += CoreWebView2_SourceChanged;
			webView.CoreWebView2.NavigationStarting += CoreWebView2_NavigationStarting;
			webView.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
		}

		try
		{
			var isDarkTheme = DataContext is ViewModels.MainWindowViewModel viewModel && viewModel.IsDarkTheme;
			webView.CoreWebView2.Profile.PreferredColorScheme =
				isDarkTheme
					? CoreWebView2PreferredColorScheme.Dark
					: CoreWebView2PreferredColorScheme.Light;
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"WebView2テーマ設定エラー: {ex.GetType().Name}");
		}
	}

	/// <summary>
	/// 新しいトップレベルナビゲーションの開始時に、以前のサインイン判定を無効化します。
	/// </summary>
	private void CoreWebView2_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
	{
		if (sender is not CoreWebView2 coreWebView ||
			!_chatTabStatesByCoreWebView.TryGetValue(coreWebView, out var tabState))
		{
			return;
		}

		InvalidateSignInCheck(tabState);
		tabState.IsNavigationInProgress = true;
		tabState.NavigationGeneration++;
		tabState.ActiveNavigationId = e.NavigationId;
	}

	/// <summary>
	/// 正常なトップレベルナビゲーション完了後に、アクティブなタブの判定を予約します。
	/// </summary>
	private void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
	{
		if (sender is not CoreWebView2 coreWebView ||
			!_chatTabStatesByCoreWebView.TryGetValue(coreWebView, out var tabState))
		{
			return;
		}

		if (tabState.ActiveNavigationId.HasValue && tabState.ActiveNavigationId.Value != e.NavigationId)
		{
			return;
		}

		// 初期化直後など NavigationStarting を観測できなかった場合も、完了世代を一意にする。
		if (!tabState.ActiveNavigationId.HasValue)
		{
			tabState.NavigationGeneration++;
		}

		tabState.ActiveNavigationId = null;
		tabState.IsNavigationInProgress = false;
		if (!e.IsSuccess)
		{
			return;
		}

		tabState.LastCompletedNavigationGeneration = tabState.NavigationGeneration;
		RequestSignInCheck(tabState);
	}

	/// <summary>
	/// WebView2 の表示 URL を追跡し、URL 復元が有効な場合だけ UI 状態保存を予約します。
	/// </summary>
	/// <param name="sender">URL が変化した CoreWebView2。</param>
	/// <param name="e">URL 変更イベント情報。</param>
	private void CoreWebView2_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
	{
		if (sender is not CoreWebView2 coreWebView ||
			!_chatTabStatesByCoreWebView.TryGetValue(coreWebView, out var tabState))
		{
			return;
		}

		var currentUrl = coreWebView.Source;
		if (!tabState.HasObservedNonTransientSource && IsTransientInitialWebViewSource(currentUrl))
		{
			// 初期ナビゲーション前の about:blank では、作成時に保持した起動 URL を上書きしない。
			return;
		}

		tabState.HasObservedNonTransientSource = true;
		tabState.CurrentUrl = currentUrl;
		if (_saveAndRestoreTabUrls && !_alwaysRestoreInitialTabs)
		{
			RequestDebouncedUiStateSave();
		}

		if (!e.IsNewDocument && !tabState.IsNavigationInProgress)
		{
			RequestSignInCheck(tabState);
		}
	}

	private TabItem? FindTabItemForWebView(WebView2 webView)
	{
		return _chatTabStates
			.FirstOrDefault(state => ReferenceEquals(state.WebView, webView))
			?.TabItem;
	}

	public IReadOnlyList<Grid> GetChatContentElements()
	{
		return _chatTabStates.Select(state => state.ContentElement).ToList();
	}

	private void TabControlMain_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_isUpdatingSelection)
		{
			return;
		}

		if (TabControlMain.SelectedItem is TabItem tabItem &&
			_chatTabStatesByItem.TryGetValue(tabItem, out var tabState))
		{
			SetActiveChatTab(tabState, updateSelection: false);
		}
	}

	private void WebView_GotFocus(object sender, RoutedEventArgs e)
	{
		if (sender is WebView2 webView)
		{
			SetActiveChatTab(FindTabStateForWebView(webView));
		}
	}

	private ChatTabViewState? FindTabStateForWebView(WebView2 webView)
	{
		return _chatTabStates.FirstOrDefault(state => ReferenceEquals(state.WebView, webView));
	}

	private void SetActiveChatTab(ChatTabViewState? tabState, bool updateSelection = true)
	{
		if (tabState != null && !_chatTabStates.Contains(tabState))
		{
			tabState = null;
		}

		var previousActiveTabState = _activeChatTabState;
		var activeTabChanged = !ReferenceEquals(previousActiveTabState, tabState);
		if (activeTabChanged && previousActiveTabState != null)
		{
			InvalidateSignInCheck(previousActiveTabState);
		}

		_activeChatTabState = tabState;
		ActiveChatCommandTarget = tabState?.ContentElement;

		if (updateSelection)
		{
			_isUpdatingSelection = true;
			try
			{
				TabControlMain.SelectedItem = tabState?.TabItem;
			}
			finally
			{
				_isUpdatingSelection = false;
			}
		}

		UpdateSignInWarningVisualStates();
		RequestDebouncedUiStateSave();
		if (activeTabChanged)
		{
			BeginSignInDisplayCycle(tabState);
		}
	}

	/// <summary>
	/// タブが新たに表示されたことを記録し、その表示サイクルのサインイン判定を予約します。
	/// </summary>
	private void BeginSignInDisplayCycle(ChatTabViewState? tabState)
	{
		if (tabState == null ||
			!_chatTabStates.Contains(tabState) ||
			!_signInWarningSettings.Enabled ||
			_isSettingsWindowOpen ||
			_isSignInWarningDialogOpen ||
			_isClosing)
		{
			return;
		}

		tabState.DisplayCycleGeneration++;
		RequestSignInCheck(tabState);
	}

	/// <summary>
	/// 現在の画面状態が許す場合に、指定タブのサインイン判定を遅延実行します。
	/// </summary>
	private void RequestSignInCheck(ChatTabViewState? tabState)
	{
		if (tabState == null)
		{
			return;
		}

		InvalidateSignInCheck(tabState);
		if (!CanRunSignInCheck(tabState) || tabState.WebView.CoreWebView2 is not { } coreWebView)
		{
			return;
		}

		var cancellation = new CancellationTokenSource();
		tabState.SignInCheckCancellationTokenSource = cancellation;
		var requestGeneration = tabState.SignInCheckRequestGeneration;
		var navigationGeneration = tabState.NavigationGeneration;
		var settingsGeneration = _signInWarningSettingsGeneration;
		var displayCycleGeneration = tabState.DisplayCycleGeneration;
		var source = coreWebView.Source;
		var settings = _signInWarningSettings;

		_ = RunSignInCheckAsync(
			tabState,
			coreWebView,
			settings,
			source,
			requestGeneration,
			navigationGeneration,
			settingsGeneration,
			displayCycleGeneration,
			cancellation);
	}

	/// <summary>
	/// 遅延後も要求が最新であることを確認し、未サインイン時だけ警告します。
	/// </summary>
	private async Task RunSignInCheckAsync(
		ChatTabViewState tabState,
		CoreWebView2 coreWebView,
		SignInWarningSettings settings,
		string source,
		long requestGeneration,
		long navigationGeneration,
		long settingsGeneration,
		long displayCycleGeneration,
		CancellationTokenSource cancellation)
	{
		try
		{
			if (settings.DetectionDelayMs > 0)
			{
				await Task.Delay(settings.DetectionDelayMs, cancellation.Token);
			}

			if (!IsSignInCheckCurrent(
				tabState,
				coreWebView,
				source,
				requestGeneration,
				navigationGeneration,
				settingsGeneration,
				displayCycleGeneration))
			{
				return;
			}

			var result = await _serviceSignInDetector!.DetectAsync(coreWebView, tabState.Site, settings);
			Debug.WriteLine(
				$"[SignInWarning] service={result.ServiceName}, status={result.Status}, evidence={result.EvidenceType}, rule={result.MatchedRuleIndex}, reason={result.Reason}");

			if (!IsSignInCheckCurrent(
				tabState,
				coreWebView,
				source,
				requestGeneration,
				navigationGeneration,
				settingsGeneration,
				displayCycleGeneration))
			{
				return;
			}

			if (result.Status == ServiceSignInStatus.SignedIn)
			{
				tabState.LastKnownSignInStatus = ServiceSignInStatus.SignedIn;
				UpdateSignInWarningVisualState(tabState);
				return;
			}

			if (result.Status != ServiceSignInStatus.SignedOut)
			{
				return;
			}

			tabState.LastKnownSignInStatus = ServiceSignInStatus.SignedOut;
			UpdateSignInWarningVisualState(tabState);

			if (!IsSignInCheckCurrent(
				tabState,
				coreWebView,
				source,
				requestGeneration,
				navigationGeneration,
				settingsGeneration,
				displayCycleGeneration) ||
				tabState.LastWarnedDisplayCycleGeneration == displayCycleGeneration)
			{
				return;
			}

			ShowSignInSecurityWarning(tabState, result.ServiceName, displayCycleGeneration);
		}
		catch (OperationCanceledException)
		{
			// タブ切り替え、設定変更、終了処理による通常のキャンセル。
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"[SignInWarning] 判定処理に失敗しました: {ex.GetType().Name}");
		}
		finally
		{
			if (ReferenceEquals(tabState.SignInCheckCancellationTokenSource, cancellation))
			{
				tabState.SignInCheckCancellationTokenSource = null;
			}
			cancellation.Dispose();
		}
	}

	/// <summary>
	/// 未サインイン状態で質問を送信しないよう促す専用のセキュリティ警告を表示します。
	/// </summary>
	private void ShowSignInSecurityWarning(
		ChatTabViewState tabState,
		string? detectedServiceName,
		long displayCycleGeneration)
	{
		if (_windowFactory == null ||
			_isSignInWarningDialogOpen ||
			!ReferenceEquals(_activeChatTabState, tabState) ||
			tabState.DisplayCycleGeneration != displayCycleGeneration)
		{
			return;
		}

		var previousWarnedGeneration = tabState.LastWarnedDisplayCycleGeneration;
		try
		{
			var dialog = _windowFactory.CreateWindow<SignInSecurityWarningWindow>();
			var serviceName = !string.IsNullOrWhiteSpace(detectedServiceName)
				? detectedServiceName
				: !string.IsNullOrWhiteSpace(tabState.Site.Name)
					? tabState.Site.Name
					: "チャットサービス";
			dialog.Initialize(serviceName);
			dialog.Owner = this;

			_isSignInWarningDialogOpen = true;
			tabState.LastWarnedDisplayCycleGeneration = displayCycleGeneration;
			dialog.ShowDialog();
		}
		catch (Exception ex)
		{
			// 表示に失敗した場合は同じ表示サイクルで再試行できる状態へ戻す。
			tabState.LastWarnedDisplayCycleGeneration = previousWarnedGeneration;
			Debug.WriteLine($"[SignInWarning] 警告ダイアログの表示に失敗しました: {ex.GetType().Name}");
		}
		finally
		{
			_isSignInWarningDialogOpen = false;
		}
	}

	private bool CanRunSignInCheck(ChatTabViewState tabState)
	{
		return _serviceSignInDetector != null &&
			_signInWarningSettings.Enabled &&
			!_isSettingsWindowOpen &&
			!_isSignInWarningDialogOpen &&
			!_isClosing &&
			IsActive &&
			WindowState != WindowState.Minimized &&
			!Dispatcher.HasShutdownStarted &&
			_chatTabStates.Contains(tabState) &&
			ReferenceEquals(_activeChatTabState, tabState) &&
			!tabState.IsNavigationInProgress &&
			tabState.LastCompletedNavigationGeneration == tabState.NavigationGeneration;
	}

	private bool IsSignInCheckCurrent(
		ChatTabViewState tabState,
		CoreWebView2 coreWebView,
		string source,
		long requestGeneration,
		long navigationGeneration,
		long settingsGeneration,
		long displayCycleGeneration)
	{
		if (!CanRunSignInCheck(tabState) ||
			tabState.SignInCheckRequestGeneration != requestGeneration ||
			tabState.NavigationGeneration != navigationGeneration ||
			_signInWarningSettingsGeneration != settingsGeneration ||
			tabState.DisplayCycleGeneration != displayCycleGeneration ||
			!ReferenceEquals(tabState.WebView.CoreWebView2, coreWebView))
		{
			return false;
		}

		try
		{
			return string.Equals(coreWebView.Source, source, StringComparison.Ordinal);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static void InvalidateSignInCheck(ChatTabViewState tabState)
	{
		tabState.SignInCheckRequestGeneration++;
		var cancellation = tabState.SignInCheckCancellationTokenSource;
		tabState.SignInCheckCancellationTokenSource = null;
		if (cancellation == null)
		{
			return;
		}

		try
		{
			cancellation.Cancel();
		}
		finally
		{
			cancellation.Dispose();
		}
	}

	private void InvalidateAllSignInChecks()
	{
		foreach (var tabState in _chatTabStates.ToList())
		{
			InvalidateSignInCheck(tabState);
		}
	}

	private void EnsureActiveChatTab()
	{
		if (_activeChatTabState != null && _chatTabStates.Contains(_activeChatTabState))
		{
			ActiveChatCommandTarget = _activeChatTabState.ContentElement;
			return;
		}

		if (TabControlMain.SelectedItem is TabItem selectedTabItem &&
			_chatTabStatesByItem.TryGetValue(selectedTabItem, out var selectedState))
		{
			SetActiveChatTab(selectedState);
			return;
		}

		SetActiveChatTab(_chatTabStates.FirstOrDefault());
	}

	/// <summary>
	/// 現在選択されている左ペイン表示モードを画面へ適用します。
	/// </summary>
	private void ApplyLeftPaneDisplayMode()
	{
		EnsureActiveChatTab();
		UpdateTabDisplayModeButton();

		switch (_leftPaneContentDisplayMode)
		{
			case LeftPaneContentDisplayMode.VerticalSplit:
			case LeftPaneContentDisplayMode.HorizontalSplit:
				ShowSplitContentDisplay(_leftPaneContentDisplayMode);
				break;
			default:
				ShowNormalTabDisplay();
				break;
		}
	}

	/// <summary>
	/// すべてのチャットタブを指定された方向へ等分表示します。
	/// </summary>
	/// <param name="displayMode">縦分割または横分割。</param>
	private void ShowSplitContentDisplay(LeftPaneContentDisplayMode displayMode)
	{
		if (displayMode is not LeftPaneContentDisplayMode.VerticalSplit
			and not LeftPaneContentDisplayMode.HorizontalSplit)
		{
			throw new ArgumentOutOfRangeException(nameof(displayMode));
		}

		ClearSplitPanes();

		if (displayMode == LeftPaneContentDisplayMode.VerticalSplit)
		{
			SplitTabContentHost.RowDefinitions.Add(new RowDefinition
			{
				Height = new GridLength(1, GridUnitType.Star)
			});
		}
		else
		{
			SplitTabContentHost.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1, GridUnitType.Star)
			});
		}

		for (var index = 0; index < _chatTabStates.Count; index++)
		{
			var tabState = _chatTabStates[index];
			if (ReferenceEquals(tabState.TabItem.Content, tabState.ContentElement))
			{
				tabState.TabItem.Content = null;
			}

			// WPF要素は複数の親を持てないため、現在の親から外してから分割ペインへ移す。
			DetachContentElement(tabState.ContentElement);

			var pane = CreateSplitPane(tabState);
			if (displayMode == LeftPaneContentDisplayMode.VerticalSplit)
			{
				SplitTabContentHost.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1, GridUnitType.Star)
				});
				Grid.SetColumn(pane, index);
				Grid.SetRow(pane, 0);
			}
			else
			{
				SplitTabContentHost.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1, GridUnitType.Star)
				});
				Grid.SetColumn(pane, 0);
				Grid.SetRow(pane, index);
			}

			SplitTabContentHost.Children.Add(pane);
		}

		TabControlMain.Visibility = Visibility.Collapsed;
		SplitTabContentHost.Visibility = Visibility.Visible;
		UpdateSignInWarningVisualStates();
	}

	/// <summary>
	/// 分割ペイン内のチャット内容を元のタブへ戻します。
	/// </summary>
	private void ShowNormalTabDisplay()
	{
		ClearSplitPanes();

		foreach (var tabState in _chatTabStates)
		{
			if (!ReferenceEquals(tabState.TabItem.Content, tabState.ContentElement))
			{
				// 分割ペインから外した後に、元のTabItemへ同じContentElementを戻す。
				DetachContentElement(tabState.ContentElement);
				tabState.TabItem.Content = tabState.ContentElement;
			}
		}

		UpdateSignInWarningVisualStates();

		SplitTabContentHost.Visibility = Visibility.Collapsed;
		TabControlMain.Visibility = Visibility.Visible;

		if (_activeChatTabState != null)
		{
			SetActiveChatTab(_activeChatTabState);
		}
	}

	/// <summary>
	/// 1つのチャットタブを表示する分割ペインを生成します。
	/// </summary>
	/// <param name="tabState">表示対象のチャットタブ状態。</param>
	/// <returns>ヘッダーとチャット内容を持つ分割ペイン。</returns>
	private Border CreateSplitPane(ChatTabViewState tabState)
	{
		var border = new Border
		{
			BorderThickness = new Thickness(1),
			Background = Brushes.Transparent,
			HorizontalAlignment = HorizontalAlignment.Stretch,
			VerticalAlignment = VerticalAlignment.Stretch,
			Tag = tabState
		};
		border.SetResourceReference(Border.BorderBrushProperty, "MaterialDesign.Brush.Divider");
		border.MouseLeftButtonDown += SplitPane_MouseLeftButtonDown;

		var paneGrid = new Grid
		{
			HorizontalAlignment = HorizontalAlignment.Stretch,
			VerticalAlignment = VerticalAlignment.Stretch,
			Tag = tabState
		};
		paneGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		paneGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

		var headerGrid = new Grid
		{
			MinHeight = 36,
			Margin = new Thickness(4, 2, 4, 2),
			Tag = tabState
		};
		headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
		headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

		var warningIcon = new PackIcon
		{
			Kind = PackIconKind.Alert,
			Width = 16,
			Height = 16,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Visibility = Visibility.Hidden
		};
		Grid.SetColumn(warningIcon, 0);

		var title = new TextBlock
		{
			Text = tabState.DisplayName,
			TextTrimming = TextTrimming.CharacterEllipsis,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(6, 0, 4, 0)
		};
		title.SetResourceReference(TextBlock.ForegroundProperty, "MaterialDesign.Brush.Foreground");
		Grid.SetColumn(title, 1);

		var closeButton = new Button
		{
			Width = 28,
			Height = 28,
			Padding = new Thickness(0),
			Focusable = false,
			ToolTip = "タブを閉じる",
			Tag = tabState,
			Content = new PackIcon
			{
				Kind = PackIconKind.Close,
				Width = 14,
				Height = 14
			}
		};
		if (TryFindResource("MaterialDesignIconButton") is Style closeButtonStyle)
		{
			closeButton.Style = closeButtonStyle;
		}
		closeButton.PreviewMouseLeftButtonDown += SplitPaneCloseButton_PreviewMouseLeftButtonDown;
		closeButton.Click += SplitPaneCloseButton_Click;
		Grid.SetColumn(closeButton, 2);

		headerGrid.Children.Add(warningIcon);
		headerGrid.Children.Add(title);
		headerGrid.Children.Add(closeButton);
		Grid.SetRow(headerGrid, 0);

		var contentHost = new ContentControl
		{
			Content = tabState.ContentElement,
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			VerticalContentAlignment = VerticalAlignment.Stretch,
			HorizontalAlignment = HorizontalAlignment.Stretch,
			VerticalAlignment = VerticalAlignment.Stretch
		};
		Grid.SetRow(contentHost, 1);

		paneGrid.Children.Add(headerGrid);
		paneGrid.Children.Add(contentHost);
		border.Child = paneGrid;

		tabState.SplitPaneBorder = border;
		tabState.SplitContentHost = contentHost;
		tabState.SplitWarningIcon = warningIcon;
		tabState.SplitCloseButton = closeButton;
		UpdateSignInWarningVisualState(tabState);

		return border;
	}

	private void SplitPane_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
	{
		if (sender is FrameworkElement { Tag: ChatTabViewState tabState })
		{
			SetActiveChatTab(tabState);
		}
	}

	private void SplitPaneCloseButton_Click(object sender, RoutedEventArgs e)
	{
		e.Handled = true;
		if (sender is Button { Tag: ChatTabViewState tabState })
		{
			CloseChatTab(tabState.TabItem);
		}
	}

	/// <summary>
	/// 閉じる操作が親ペインへ伝播して、非アクティブなタブを選択してしまうことを防ぎます。
	/// </summary>
	private void SplitPaneCloseButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
	{
		e.Handled = true;
		if (sender is Button { Tag: ChatTabViewState tabState })
		{
			CloseChatTab(tabState.TabItem);
		}
	}

	/// <summary>
	/// 分割ペインと行・列定義を解除し、次の表示モードへ移行できる状態にします。
	/// </summary>
	private void ClearSplitPanes()
	{
		foreach (var tabState in _chatTabStates)
		{
			DetachSplitPane(tabState);
		}

		SplitTabContentHost.Children.Clear();
		SplitTabContentHost.ColumnDefinitions.Clear();
		SplitTabContentHost.RowDefinitions.Clear();
	}

	private void DetachSplitPane(ChatTabViewState tabState)
	{
		if (tabState.SplitCloseButton != null)
		{
			tabState.SplitCloseButton.PreviewMouseLeftButtonDown -= SplitPaneCloseButton_PreviewMouseLeftButtonDown;
			tabState.SplitCloseButton.Click -= SplitPaneCloseButton_Click;
			tabState.SplitCloseButton.Tag = null;
		}

		if (tabState.SplitPaneBorder != null)
		{
			tabState.SplitPaneBorder.MouseLeftButtonDown -= SplitPane_MouseLeftButtonDown;
			if (tabState.SplitPaneBorder.Parent is Panel parentPanel)
			{
				parentPanel.Children.Remove(tabState.SplitPaneBorder);
			}
			tabState.SplitPaneBorder.Tag = null;
			tabState.SplitPaneBorder.Child = null;
		}

		if (tabState.SplitContentHost != null)
		{
			if (ReferenceEquals(tabState.SplitContentHost.Content, tabState.ContentElement))
			{
				tabState.SplitContentHost.Content = null;
			}
			tabState.SplitContentHost = null;
		}

		tabState.SplitPaneBorder = null;
		tabState.SplitWarningIcon = null;
		tabState.SplitCloseButton = null;
	}

	private void DetachContentElement(FrameworkElement contentElement)
	{
		if (contentElement.Parent is Panel panel)
		{
			panel.Children.Remove(contentElement);
			return;
		}

		if (contentElement.Parent is ContentControl contentControl &&
			ReferenceEquals(contentControl.Content, contentElement))
		{
			contentControl.Content = null;
			return;
		}

		if (contentElement.Parent is ContentPresenter contentPresenter &&
			ReferenceEquals(contentPresenter.Content, contentElement))
		{
			contentPresenter.Content = null;
			return;
		}

		if (contentElement.Parent is Decorator decorator &&
			ReferenceEquals(decorator.Child, contentElement))
		{
			decorator.Child = null;
			return;
		}

		var logicalParent = LogicalTreeHelper.GetParent(contentElement);
		if (logicalParent is ContentControl logicalContentControl &&
			ReferenceEquals(logicalContentControl.Content, contentElement))
		{
			logicalContentControl.Content = null;
		}
		else if (logicalParent is ContentPresenter logicalContentPresenter &&
			ReferenceEquals(logicalContentPresenter.Content, contentElement))
		{
			logicalContentPresenter.Content = null;
		}
		else if (logicalParent is TabItem tabItem &&
			ReferenceEquals(tabItem.Content, contentElement))
		{
			tabItem.Content = null;
		}
	}

	/// <summary>
	/// 全タブのサインイン警告とアクティブ状態を、一貫した優先順位で表示します。
	/// </summary>
	private void UpdateSignInWarningVisualStates()
	{
		foreach (var tabState in _chatTabStates)
		{
			UpdateSignInWarningVisualState(tabState);
		}
	}

	/// <summary>
	/// 未サインイン警告をアクティブ表示より優先してタブと分割ペインへ反映します。
	/// </summary>
	private void UpdateSignInWarningVisualState(ChatTabViewState tabState)
	{
		var hasWarning = _signInWarningSettings.Enabled &&
			tabState.LastKnownSignInStatus == ServiceSignInStatus.SignedOut;
		var warningVisibility = hasWarning ? Visibility.Visible : Visibility.Hidden;
		var warningBrushKey = GetSignInWarningBrushResourceKey();

		if (tabState.TabHeaderWarningIcon != null)
		{
			tabState.TabHeaderWarningIcon.Visibility = warningVisibility;
			tabState.TabHeaderWarningIcon.SetResourceReference(Control.ForegroundProperty, warningBrushKey);
			tabState.TabHeaderWarningIcon.ToolTip = hasWarning ? SignInWarningHelpText : null;
			AutomationProperties.SetHelpText(
				tabState.TabHeaderWarningIcon,
				hasWarning ? SignInWarningHelpText : string.Empty);
		}

		if (tabState.TabHeaderWarningBorder != null)
		{
			tabState.TabHeaderWarningBorder.BorderThickness = hasWarning
				? new Thickness(0, 0, 0, 2)
				: new Thickness(0);
			tabState.TabHeaderWarningBorder.SetResourceReference(Border.BorderBrushProperty, warningBrushKey);
			tabState.TabHeaderWarningBorder.ToolTip = hasWarning ? SignInWarningHelpText : null;
			AutomationProperties.SetHelpText(
				tabState.TabHeaderWarningBorder,
				hasWarning ? SignInWarningHelpText : string.Empty);
		}

		if (tabState.SplitWarningIcon != null)
		{
			tabState.SplitWarningIcon.Visibility = warningVisibility;
			tabState.SplitWarningIcon.SetResourceReference(Control.ForegroundProperty, warningBrushKey);
			tabState.SplitWarningIcon.ToolTip = hasWarning ? SignInWarningHelpText : null;
			AutomationProperties.SetHelpText(
				tabState.SplitWarningIcon,
				hasWarning ? SignInWarningHelpText : string.Empty);
		}

		if (tabState.SplitPaneBorder == null)
		{
			return;
		}

		var isActive = ReferenceEquals(tabState, _activeChatTabState);
		tabState.SplitPaneBorder.BorderThickness = hasWarning
			? new Thickness(isActive ? 3 : 2)
			: new Thickness(isActive ? 2 : 1);
		tabState.SplitPaneBorder.SetResourceReference(
			Border.BorderBrushProperty,
			hasWarning
				? warningBrushKey
				: isActive
					? "MaterialDesign.Brush.Primary"
					: "MaterialDesign.Brush.Divider");
		tabState.SplitPaneBorder.ToolTip = hasWarning ? SignInWarningHelpText : null;
		AutomationProperties.SetHelpText(
			tabState.SplitPaneBorder,
			hasWarning ? SignInWarningHelpText : string.Empty);
	}

	private static object GetSignInWarningBrushResourceKey()
	{
		return SystemParameters.HighContrast
			? SystemColors.WindowTextBrushKey
			: "MaterialDesign.Brush.ValidationError";
	}

	/// <summary>
	/// 切替ボタンへ現在の表示モードと次の操作を反映します。
	/// </summary>
	private void UpdateTabDisplayModeButton()
	{
		if (ToggleTabDisplayModeButton == null || ToggleTabDisplayModeIcon == null || ToggleTabDisplayModeText == null)
		{
			return;
		}

		var (text, icon, toolTip, isSplitMode) = _leftPaneContentDisplayMode switch
		{
			LeftPaneContentDisplayMode.VerticalSplit => (
				"縦分割",
				PackIconKind.ViewColumnOutline,
				"現在: 縦分割。クリックすると横分割に切り替えます",
				true),
			LeftPaneContentDisplayMode.HorizontalSplit => (
				"横分割",
				PackIconKind.ViewAgendaOutline,
				"現在: 横分割。クリックするとタブ表示に切り替えます",
				true),
			_ => (
				"タブ表示",
				PackIconKind.Tab,
				"現在: タブ表示。クリックすると縦分割に切り替えます",
				false)
		};

		ToggleTabDisplayModeButton.ToolTip = toolTip;
		AutomationProperties.SetName(ToggleTabDisplayModeButton, toolTip);
		ToggleTabDisplayModeIcon.Kind = icon;
		ToggleTabDisplayModeText.Text = text;

		// 動的リソース参照を使い、アプリ実行中のテーマ切替にも色を追従させる。
		if (isSplitMode)
		{
			ToggleTabDisplayModeButton.SetResourceReference(
				Control.ForegroundProperty,
				"MaterialDesign.Brush.Primary.Foreground");
			ToggleTabDisplayModeButton.SetResourceReference(
				Control.BackgroundProperty,
				"MaterialDesign.Brush.Primary");
			ToggleTabDisplayModeButton.SetResourceReference(
				Control.BorderBrushProperty,
				"MaterialDesign.Brush.Primary");
			return;
		}

		ToggleTabDisplayModeButton.SetResourceReference(
			Control.ForegroundProperty,
			"MaterialDesign.Brush.Foreground");
		ToggleTabDisplayModeButton.Background = Brushes.Transparent;
		ToggleTabDisplayModeButton.SetResourceReference(
			Control.BorderBrushProperty,
			"MaterialDesign.Brush.Divider");
	}

	private void MainWindow_Loaded(object sender, RoutedEventArgs e)
	{
		// ウィンドウがロードされた後に履歴ビューを最下部にスクロール
		var slackHistoryView = FindName("SlackHistoryView") as Core.Controls.SlackStyleHistoryView;
		slackHistoryView?.ScrollToLatestHistory();

		// 初期ナビゲーションがアクティブ化前に完了した場合も、初回表示サイクル内で判定する。
		RequestSignInCheck(_activeChatTabState);

		// 一度だけ実行するためにイベントハンドラを削除
		Loaded -= MainWindow_Loaded;
	}

	private void MainWindow_SizeOrPositionChanged(object sender, SizeChangedEventArgs e)
	{
		RequestDebouncedUiStateSave();
	}

	private void MainWindow_LocationChanged(object? sender, EventArgs e)
	{
		RequestDebouncedUiStateSave();
	}

	private void MainWindow_StateChanged(object? sender, EventArgs e)
	{
		RequestDebouncedUiStateSave();
		if (WindowState == WindowState.Minimized)
		{
			InvalidateAllSignInChecks();
			_isExternalReactivationPending = true;
		}
		else if (IsActive)
		{
			ConsumeExternalReactivation();
		}
	}

	private void MainWindow_Activated(object? sender, EventArgs e)
	{
		ConsumeExternalReactivation();
	}

	private void MainWindow_Deactivated(object? sender, EventArgs e)
	{
		InvalidateAllSignInChecks();
		if (!_isSettingsWindowOpen &&
			!_isSignInWarningDialogOpen &&
			!_isClosing &&
			WindowState != WindowState.Minimized)
		{
			_isExternalReactivationPending = true;
		}
	}

	/// <summary>
	/// 外部アプリから戻った時または最小化から復元した時に、一度だけ新しい表示サイクルを開始します。
	/// </summary>
	private void ConsumeExternalReactivation()
	{
		if (!_isExternalReactivationPending ||
			_isSettingsWindowOpen ||
			_isSignInWarningDialogOpen ||
			_isClosing ||
			WindowState == WindowState.Minimized)
		{
			return;
		}

		_isExternalReactivationPending = false;
		BeginSignInDisplayCycle(_activeChatTabState);
	}

	private void MainViewModel_UiStateChanged(object? sender, EventArgs e)
	{
		RequestDebouncedUiStateSave();
	}

	/// <summary>
	/// テーマメニューで保存モードが変更された時に、対応する実効テーマを適用します。
	/// </summary>
	private void MainViewModel_ThemeModeChanged(object? sender, EventArgs e)
	{
		ApplySelectedThemeMode(useLightFallback: false);
	}

	/// <summary>
	/// テーマを選択した後にポップアップを閉じます。
	/// </summary>
	private void ThemeMenuItem_Click(object sender, RoutedEventArgs e)
	{
		ThemeMenuButton.IsPopupOpen = false;
	}

	private void UiStateSaveTimer_Tick(object? sender, EventArgs e)
	{
		_uiStateSaveTimer.Stop();
		SaveCurrentUiStateImmediately();
	}

	private void RequestDebouncedUiStateSave()
	{
		if (_suppressUiStateSave || _isSettingsWindowOpen)
		{
			return;
		}

		_uiStateSaveTimer.Stop();
		_uiStateSaveTimer.Start();
	}

	/// <summary>
	/// 現在の UI 状態を直ちに保存します。
	/// </summary>
	/// <param name="showErrorMessage">保存失敗時に警告を表示するかどうか。</param>
	/// <param name="uiStateToPreserve">設定画面終了直後の保存で維持する、再読込済みの UI 状態。</param>
	private void SaveCurrentUiStateImmediately(
		bool showErrorMessage = false,
		UiStateSettings? uiStateToPreserve = null)
	{
		if (_settingsService == null)
		{
			return;
		}

		try
		{
			_uiStateSaveTimer.Stop();
			_settingsService.SaveUiState(CaptureUiState(uiStateToPreserve));
		}
		catch (Exception ex)
		{
			// CurrentUrl を例外本文経由でログや画面へ露出させない。
			Debug.WriteLine($"UI状態の保存に失敗しました: {ex.GetType().Name}");
			if (showErrorMessage)
			{
				MessageBox.Show(
					"現在の状態を settings.toml に保存できませんでした。",
					"設定保存エラー",
					MessageBoxButton.OK,
					MessageBoxImage.Warning);
			}
		}
	}

	/// <summary>
	/// 実行中の画面から保存可能な UI 状態を取得します。
	/// </summary>
	/// <param name="uiStateToPreserve">画面へ適用できない値を直後の保存で維持するための UI 状態。</param>
	/// <returns>settings.toml へ保存する UI 状態。</returns>
	private UiStateSettings CaptureUiState(UiStateSettings? uiStateToPreserve = null)
	{
		var viewModel = _mainViewModel ?? DataContext as ViewModels.MainWindowViewModel;
		var activeIndex = _activeChatTabState == null
			? 0
			: Math.Max(0, _chatTabStates.IndexOf(_activeChatTabState));
		var windowBounds = GetRestorableWindowBounds();

		return new UiStateSettings
		{
			ActiveLeftTabIndex = activeIndex,
			PaneDisplayMode = viewModel?.GetPaneDisplayMode() ?? "TwoPane",
			RightPaneSelectedTab = NormalizeRightPaneSelectedTab(viewModel?.RightPaneSelectedTab),
			// System は null のまま保存し、現在の Windows テーマを固定値へ変換しない。
			IsDarkTheme = viewModel == null ? null : viewModel.SelectedThemeMode.ToNullableBoolean(),
			ExecuteAfterSend = viewModel?.ExecuteAfterSend,
			WindowWidth = IsValidWindowDimension(windowBounds.Width) ? windowBounds.Width : null,
			WindowHeight = IsValidWindowDimension(windowBounds.Height) ? windowBounds.Height : null,
			// 位置復元が無効なら座標を画面へ適用できないため、設定画面で保存された値を一度だけ維持する。
			WindowLeft = uiStateToPreserve is { RestoreWindowPosition: false }
				? uiStateToPreserve.WindowLeft
				: IsFinite(windowBounds.Left) ? windowBounds.Left : null,
			WindowTop = uiStateToPreserve is { RestoreWindowPosition: false }
				? uiStateToPreserve.WindowTop
				: IsFinite(windowBounds.Top) ? windowBounds.Top : null,
			RestoreWindowPosition = _restoreWindowPosition,
			LeftPaneTabs = _chatTabStates.Select(tabState => new LeftPaneTabState
			{
				SiteName = tabState.Site.Name,
				Url = tabState.Site.Url,
				DisplayName = tabState.DisplayName,
				CurrentUrl = GetPersistableCurrentUrl(tabState)
			}).ToList()
		};
	}

	/// <summary>
	/// タブの最新 URL を共通ポリシーで検証し、保存可能な場合だけ返します。
	/// </summary>
	/// <param name="tabState">保存対象のチャットタブ状態。</param>
	/// <returns>保存可能な絶対 URL。保存しない場合は空文字列。</returns>
	private string GetPersistableCurrentUrl(ChatTabViewState tabState)
	{
		if (!_saveAndRestoreTabUrls || _alwaysRestoreInitialTabs)
		{
			return string.Empty;
		}

		string? liveUrl = null;
		try
		{
			if (tabState.WebView.CoreWebView2 is { } coreWebView)
			{
				liveUrl = coreWebView.Source;
			}
		}
		catch (Exception ex)
		{
			// WebView2 の終了処理と競合した場合は、最後に通知された URL で検証を続ける。
			Debug.WriteLine($"WebView2 URL 取得エラー: {ex.GetType().Name}");
		}

		if (ChatTabUrlPolicy.TryGetRestorableUri(tabState.Site, liveUrl, out var liveUri))
		{
			return liveUri.AbsoluteUri;
		}

		// 初期 URL が WebView2.Source に反映される前だけ、タブ作成時の検証済み URL を使用する。
		if (liveUrl != null &&
			(tabState.HasObservedNonTransientSource || !IsTransientInitialWebViewSource(liveUrl)))
		{
			return string.Empty;
		}

		return ChatTabUrlPolicy.TryGetRestorableUri(tabState.Site, tabState.CurrentUrl, out var currentUri)
			? currentUri.AbsoluteUri
			: string.Empty;
	}

	private static bool IsTransientInitialWebViewSource(string? source)
	{
		return string.IsNullOrWhiteSpace(source) ||
			string.Equals(source.Trim(), "about:blank", StringComparison.OrdinalIgnoreCase);
	}

	private Rect GetRestorableWindowBounds()
	{
		if (WindowState == WindowState.Normal)
		{
			return new Rect(Left, Top, Width, Height);
		}

		return RestoreBounds;
	}

	private static bool IsValidWindowDimension(double? value)
	{
		return value.HasValue && IsValidWindowDimension(value.Value);
	}

	private static bool IsValidWindowDimension(double value)
	{
		return IsFinite(value) && value > 0;
	}

	private static bool IsFinite(double? value)
	{
		return value.HasValue && IsFinite(value.Value);
	}

	private static bool IsFinite(double value)
	{
		return !double.IsNaN(value) && !double.IsInfinity(value);
	}

	private static string NormalizeRightPaneSelectedTab(string? value)
	{
		return string.Equals(value, "Template", StringComparison.OrdinalIgnoreCase)
			? "Template"
			: "History";
	}

	private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
	{
		SaveCurrentUiStateImmediately(showErrorMessage: true);

		if (_windowFactory == null)
		{
			return;
		}

		_isSettingsWindowOpen = true;
		_uiStateSaveTimer.Stop();
		InvalidateAllSignInChecks();
		try
		{
			var dlg = _windowFactory.CreateWindow<SettingsWindow>();
			dlg.Owner = this;
			dlg.ShowDialog();
		}
		finally
		{
			// 設定画面で保存された全 UI 状態を先に適用し、古い画面値で上書きしない。
			var reloadResult = ReloadRuntimeSettings();
			_isSettingsWindowOpen = false;
			if (reloadResult is { } result)
			{
				SaveCurrentUiStateImmediately(uiStateToPreserve: result.UiState);
				if (result.Action == SignInWarningReloadAction.BeginDisplayCycle)
				{
					BeginSignInDisplayCycle(_activeChatTabState);
				}
				else if (result.Action == SignInWarningReloadAction.RequestCurrentCycle)
				{
					RequestSignInCheck(_activeChatTabState);
				}
			}
			else
			{
				// 読込失敗時は実行中の設定と表示サイクルを維持し、開く前に取り消した判定だけを再予約する。
				RequestSignInCheck(_activeChatTabState);
			}
		}
	}

	/// <summary>
	/// settings.toml から実行中に反映可能な UI 状態とサインイン警告設定を再読込します。
	/// </summary>
	/// <returns>再読込した UI 状態と必要な再判定方法。失敗した場合は <see langword="null"/>。</returns>
	private (UiStateSettings UiState, SignInWarningReloadAction Action)? ReloadRuntimeSettings()
	{
		if (_settingsService == null)
		{
			return null;
		}

		var previousSuppressUiStateSave = _suppressUiStateSave;
		_suppressUiStateSave = true;
		try
		{
			var config = _settingsService.Load();
			var uiState = config.Config.UiState;
			var tabRestoreSettings = config.Config.TabRestoreSettings;
			var reloadedSignInWarningSettings = config.Config.SignInWarningSettings;
			var wasSignInWarningEnabled = _signInWarningSettings.Enabled;
			var detectorsChanged = !AreServiceSignInDetectorsEquivalent(
				_signInWarningSettings.ServiceDetectors,
				reloadedSignInWarningSettings.ServiceDetectors);
			var previousActiveTabState = _activeChatTabState;

			InvalidateAllSignInChecks();
			_signInWarningSettingsGeneration++;
			_signInWarningSettings = reloadedSignInWarningSettings;
			_restoreWindowPosition = uiState.RestoreWindowPosition;
			_saveAndRestoreTabUrls = tabRestoreSettings.SaveAndRestoreTabUrls;
			_alwaysRestoreInitialTabs = tabRestoreSettings.AlwaysRestoreInitialTabs;

			if (_mainViewModel != null)
			{
				_mainViewModel.SelectedThemeMode = uiState.IsDarkTheme.ToThemeMode();
				_mainViewModel.ExecuteAfterSend = uiState.ExecuteAfterSend ?? false;
				_mainViewModel.RightPaneSelectedTab = NormalizeRightPaneSelectedTab(uiState.RightPaneSelectedTab);
				_mainViewModel.ApplyPaneDisplayMode(uiState.PaneDisplayMode);
			}

			if (_chatTabStates.Count > 0)
			{
				var activeTabIndex = Math.Clamp(uiState.ActiveLeftTabIndex, 0, _chatTabStates.Count - 1);
				SetActiveChatTab(_chatTabStates[activeTabIndex]);
			}
			else
			{
				SetActiveChatTab(null);
			}

			if (!reloadedSignInWarningSettings.Enabled ||
				!wasSignInWarningEnabled ||
				detectorsChanged)
			{
				ResetAllSignInWarningStates();
			}
			else
			{
				UpdateSignInWarningVisualStates();
			}

			RestoreWindowPlacement(uiState);
			var action = !reloadedSignInWarningSettings.Enabled
				? SignInWarningReloadAction.None
				: !wasSignInWarningEnabled ||
					detectorsChanged ||
					!ReferenceEquals(previousActiveTabState, _activeChatTabState)
					? SignInWarningReloadAction.BeginDisplayCycle
					: SignInWarningReloadAction.RequestCurrentCycle;
			return (uiState, action);
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"UI状態設定の再読み込みに失敗しました: {ex.GetType().Name}");
			return null;
		}
		finally
		{
			_suppressUiStateSave = previousSuppressUiStateSave;
		}
	}

	/// <summary>
	/// サービス検出条件を保存順も含めて比較します。
	/// </summary>
	private static bool AreServiceSignInDetectorsEquivalent(
		IReadOnlyList<ServiceSignInDetectorSettings>? left,
		IReadOnlyList<ServiceSignInDetectorSettings>? right)
	{
		if (ReferenceEquals(left, right))
		{
			return true;
		}

		if (left == null || right == null || left.Count != right.Count)
		{
			return false;
		}

		for (var index = 0; index < left.Count; index++)
		{
			var leftDetector = left[index];
			var rightDetector = right[index];
			if (!string.Equals(leftDetector.ServiceName, rightDetector.ServiceName, StringComparison.Ordinal) ||
				!AreStringListsEquivalent(leftDetector.HostPatterns, rightDetector.HostPatterns) ||
				!AreStringListsEquivalent(leftDetector.SignedOutPathPrefixes, rightDetector.SignedOutPathPrefixes) ||
				!AreStringListsEquivalent(leftDetector.SignedOutSelectors, rightDetector.SignedOutSelectors) ||
				!AreStringListsEquivalent(leftDetector.SignedInSelectors, rightDetector.SignedInSelectors))
			{
				return false;
			}
		}

		return true;
	}

	private static bool AreStringListsEquivalent(
		IReadOnlyList<string>? left,
		IReadOnlyList<string>? right)
	{
		if (ReferenceEquals(left, right))
		{
			return true;
		}

		return left != null &&
			right != null &&
			left.SequenceEqual(right, StringComparer.Ordinal);
	}

	/// <summary>
	/// 設定変更後に全タブの判定結果と表示サイクルを未判定状態へ戻します。
	/// </summary>
	private void ResetAllSignInWarningStates()
	{
		foreach (var tabState in _chatTabStates)
		{
			tabState.DisplayCycleGeneration = 0;
			tabState.LastWarnedDisplayCycleGeneration = -1;
			tabState.LastKnownSignInStatus = ServiceSignInStatus.Unknown;
		}

		UpdateSignInWarningVisualStates();
	}

	private void WebView_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		// Ctrl+Homeが押された場合
		if (e.Key == Key.Home && Keyboard.Modifiers == ModifierKeys.Control)
		{
			if (sender is WebView2 webView && webView.CoreWebView2 != null)
			{
				// JavaScriptでページの先頭にスクロール
				webView.ExecuteScriptAsync("window.scrollTo(0, 0);");

				// イベントを処理済みとしてマーク（タブコントロールに伝播しないように）
				e.Handled = true;
			}
		}
	}

	private void TabControlMain_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		// タブコントロール内でのCtrl+Homeが押された場合
		if (e.Key == Key.Home)
		{
			// 現在選択されているタブのコンテンツを取得
			if (TabControlMain.SelectedItem is TabItem tabItem &&
				tabItem.Content is Grid grid)
			{
				// GridからWebView2を検索
				var webView = grid.Children.OfType<WebView2>().FirstOrDefault();
				if (webView != null)
				{
					// WebViewのKeyDownイベントに処理を任せる
					// このイベントハンドラでは何もしない
					e.Handled = true;
				}
			}
		}
		else if (e.Key == Key.End)
		{
			// 現在選択されているタブのコンテンツを取得
			if (TabControlMain.SelectedItem is TabItem tabItem &&
				tabItem.Content is Grid grid)
			{
				// GridからWebView2を検索
				var webView = grid.Children.OfType<WebView2>().FirstOrDefault();
				if (webView != null)
				{
					// WebViewのKeyDownイベントに処理を任せる
					// このイベントハンドラでは何もしない
					e.Handled = true;
				}
			}
		}
	}

	private void TemplateTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
	{
		if (DataContext is ViewModels.MainWindowViewModel viewModel)
		{
			viewModel.SelectedTemplateNode = e.NewValue as TemplateTreeNode;
		}
	}

	private void TemplateTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
	{
		if (DataContext is not ViewModels.MainWindowViewModel viewModel)
		{
			return;
		}

		var treeViewItem = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
		if (treeViewItem?.DataContext is not TemplateTreeNode node || node.IsDirectory)
		{
			return;
		}

		if (viewModel.ApplyTemplateNodeCommand.CanExecute(node))
		{
			viewModel.ApplyTemplateNodeCommand.Execute(node);
			e.Handled = true;
		}
	}

	private void TemplateTreeView_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter || DataContext is not ViewModels.MainWindowViewModel viewModel)
		{
			return;
		}

		var node = viewModel.SelectedTemplateNode;
		if (node == null || node.IsDirectory)
		{
			return;
		}

		if (viewModel.ApplyTemplateNodeCommand.CanExecute(node))
		{
			viewModel.ApplyTemplateNodeCommand.Execute(node);
			e.Handled = true;
		}
	}

	private static T? FindAncestor<T>(DependencyObject? current)
		where T : DependencyObject
	{
		while (current != null)
		{
			if (current is T target)
			{
				return target;
			}

			current = VisualTreeHelper.GetParent(current);
		}

		return null;
	}

	private void GridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
	{
		if (_mainGrid != null && DataContext is ViewModels.MainWindowViewModel viewModel)
		{
			// 現在の列幅を取得
			var leftWidth = _mainGrid.ColumnDefinitions[0].ActualWidth;
			var rightWidth = _mainGrid.ColumnDefinitions[2].ActualWidth;

			// 比率に基づいた新しいGridLengthを作成
			double totalWidth = leftWidth + rightWidth;
			var newLeftWidth = new GridLength(leftWidth / totalWidth, GridUnitType.Star);
			var newRightWidth = new GridLength(rightWidth / totalWidth, GridUnitType.Star);

			// ViewModelに保存
			viewModel.SaveColumnWidths(newLeftWidth, newRightWidth);
		}
	}

	/// <summary>
	/// 現在選択されているモードから実効テーマを決定し、画面全体へ適用します。
	/// </summary>
	/// <param name="useLightFallback">Windows テーマを取得できない場合にライトを適用するかどうか。</param>
	private void ApplySelectedThemeMode(bool useLightFallback)
	{
		if (_mainViewModel == null)
		{
			return;
		}

		bool isDarkTheme;
		switch (_mainViewModel.SelectedThemeMode)
		{
			case AppThemeMode.Dark:
				isDarkTheme = true;
				break;
			case AppThemeMode.Light:
				isDarkTheme = false;
				break;
			default:
				if (!TryGetSystemDarkMode(out isDarkTheme))
				{
					if (!useLightFallback)
					{
						return;
					}

					isDarkTheme = false;
				}
				break;
		}

		ApplyEffectiveTheme(isDarkTheme);
	}

	/// <summary>
	/// Material Design、AvalonEdit、初期化済み WebView2 へ同じ実効テーマを適用します。
	/// </summary>
	private void ApplyEffectiveTheme(bool isDarkTheme)
	{
		if (_mainViewModel != null)
		{
			_mainViewModel.IsDarkTheme = isDarkTheme;
		}

		var paletteHelper = new PaletteHelper();
		var theme = paletteHelper.GetTheme();
		theme.SetBaseTheme(isDarkTheme ? BaseTheme.Dark : BaseTheme.Light);
		paletteHelper.SetTheme(theme);

		_avalonEditor?.ApplyTheme(isDarkTheme);
		foreach (var tabState in _chatTabStates)
		{
			if (tabState.WebView.CoreWebView2 == null)
			{
				continue;
			}

			try
			{
				tabState.WebView.CoreWebView2.Profile.PreferredColorScheme = isDarkTheme
					? CoreWebView2PreferredColorScheme.Dark
					: CoreWebView2PreferredColorScheme.Light;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"WebView2テーマ設定エラー: {ex.GetType().Name}");
			}
		}

		// テーマまたはハイコントラスト変更後も、警告色と通常色の優先順位を維持する。
		UpdateSignInWarningVisualStates();
	}

	/// <summary>
	/// Windows のアプリテーマ設定を読み取ります。
	/// </summary>
	/// <param name="isDarkMode">取得できた実効テーマ。</param>
	/// <returns>設定を取得できた場合は true。それ以外は false。</returns>
	private static bool TryGetSystemDarkMode(out bool isDarkMode)
	{
		isDarkMode = false;
		try
		{
			using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
			if (key?.GetValue("AppsUseLightTheme") is not int appsUseLightTheme)
			{
				Debug.WriteLine("Windowsテーマ設定を取得できませんでした。");
				return false;
			}

			isDarkMode = appsUseLightTheme == 0;
			return true;
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Windowsテーマ設定の取得に失敗しました: {ex.GetType().Name}");
			return false;
		}
	}

	/// <summary>
	/// Windows テーマ変更通知を一度だけ購読します。
	/// </summary>
	private void SubscribeToSystemThemeChanges()
	{
		if (_isSystemThemeEventSubscribed)
		{
			return;
		}

		SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
		_isSystemThemeEventSubscribed = true;
	}

	/// <summary>
	/// OS の表示設定変更に合わせて、実効テーマまたは警告のハイコントラスト表示を更新します。
	/// </summary>
	private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
	{
		if (Dispatcher.HasShutdownStarted)
		{
			return;
		}

		Dispatcher.BeginInvoke(() =>
		{
			if (_mainViewModel?.SelectedThemeMode == AppThemeMode.System)
			{
				ApplySelectedThemeMode(useLightFallback: false);
			}

			UpdateSignInWarningVisualStates();
		});
	}

	/// <summary>
	/// 静的な Windows 通知イベントの購読を解除します。
	/// </summary>
	private void UnsubscribeFromSystemThemeChanges()
	{
		if (!_isSystemThemeEventSubscribed)
		{
			return;
		}

		SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
		_isSystemThemeEventSubscribed = false;
	}

	/// <summary>
	/// ウィンドウを閉じる前に非同期判定を無効化し、終了後の警告表示を防ぎます。
	/// </summary>
	protected override void OnClosing(CancelEventArgs e)
	{
		_isClosing = true;
		InvalidateAllSignInChecks();
		base.OnClosing(e);

		if (e.Cancel)
		{
			_isClosing = false;
			BeginSignInDisplayCycle(_activeChatTabState);
		}
	}

	protected override void OnClosed(EventArgs e)
	{
		InvalidateAllSignInChecks();
		SaveCurrentUiStateImmediately();
		_suppressUiStateSave = true;
		_uiStateSaveTimer.Stop();

		if (_mainViewModel != null)
		{
			_mainViewModel.ThemeModeChanged -= MainViewModel_ThemeModeChanged;
			_mainViewModel.UiStateChanged -= MainViewModel_UiStateChanged;
		}
		UnsubscribeFromSystemThemeChanges();

		foreach (var tabState in _chatTabStates.ToList())
		{
			DisposeChatTab(tabState.TabItem);
		}
		_chatTabStatesByCoreWebView.Clear();
		ClearSplitPanes();
		TabControlMain.Items.Clear();
		TabControlMain.PreviewKeyDown -= TabControlMain_PreviewKeyDown;
		_uiStateSaveTimer.Tick -= UiStateSaveTimer_Tick;
		ToggleTabDisplayModeButton.Click -= ToggleTabDisplayModeButton_Click;
		TabControlMain.SelectionChanged -= TabControlMain_SelectionChanged;
		SizeChanged -= MainWindow_SizeOrPositionChanged;
		LocationChanged -= MainWindow_LocationChanged;
		StateChanged -= MainWindow_StateChanged;
		Activated -= MainWindow_Activated;
		Deactivated -= MainWindow_Deactivated;
		base.OnClosed(e);
	}
}
