using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AIChatHelper.Views;

/// <summary>
/// 未サインイン状態での質問送信に伴う情報取り扱いリスクを通知するモーダルウィンドウです。
/// </summary>
public partial class SignInSecurityWarningWindow : Window
{
	private bool _isInitialized;

	public SignInSecurityWarningWindow()
	{
		InitializeComponent();
		Loaded += SignInSecurityWarningWindow_Loaded;
	}

	/// <summary>
	/// 検出したサービス名を使用して警告見出しを初期化します。
	/// </summary>
	/// <param name="serviceName">警告対象のチャットサービス名。</param>
	public void Initialize(string serviceName)
	{
		if (_isInitialized)
		{
			throw new InvalidOperationException("警告ウィンドウは既に初期化されています。");
		}

		_isInitialized = true;
		var displayServiceName = string.IsNullOrWhiteSpace(serviceName)
			? "チャットサービス"
			: serviceName.Trim();
		ServiceHeadingText.Text = $"{displayServiceName} をこのまま使用しないでください";
		System.Windows.Automation.AutomationProperties.SetName(ServiceHeadingText, ServiceHeadingText.Text);
	}

	private void SignInSecurityWarningWindow_Loaded(object sender, RoutedEventArgs e)
	{
		Loaded -= SignInSecurityWarningWindow_Loaded;

		// 小さい作業領域でも本文と閉じる操作が画面内に収まるように制限する。
		var availableWidth = Math.Max(320, SystemParameters.WorkArea.Width - 48);
		var availableHeight = Math.Max(320, SystemParameters.WorkArea.Height - 48);
		MinWidth = Math.Min(420, availableWidth);
		MaxWidth = availableWidth;
		MaxHeight = availableHeight;
		Width = Math.Min(560, availableWidth);

		object warningBrushKey = SystemParameters.HighContrast
			? SystemColors.WindowTextBrushKey
			: "MaterialDesign.Brush.ValidationError";
		WarningBorder.SetResourceReference(Border.BorderBrushProperty, warningBrushKey);
		WarningIcon.SetResourceReference(Control.ForegroundProperty, warningBrushKey);
		ServiceHeadingText.SetResourceReference(TextBlock.ForegroundProperty, warningBrushKey);
		CloseButton.Focus();
		Keyboard.Focus(CloseButton);
	}

	private void CloseButton_Click(object sender, RoutedEventArgs e)
	{
		Close();
	}

	private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Escape)
		{
			return;
		}

		e.Handled = true;
		Close();
	}
}
