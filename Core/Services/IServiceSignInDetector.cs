using AIChatHelper.Models;
using Microsoft.Web.WebView2.Core;

namespace AIChatHelper.Core.Services;

/// <summary>
/// WebView2 に表示中のチャットサービスについて、サインイン状態を安全な画面情報だけから判定します。
/// </summary>
public interface IServiceSignInDetector
{
	/// <summary>
	/// 現在のトップレベル文書を調べ、サインイン状態を返します。
	/// </summary>
	/// <param name="coreWebView">判定対象の WebView2。</param>
	/// <param name="registeredSite">タブを作成した登録チャットサイト。</param>
	/// <param name="settings">検証済みのサービス別判定設定。</param>
	Task<ServiceSignInDetectionResult> DetectAsync(
		CoreWebView2 coreWebView,
		ChatSite registeredSite,
		SignInWarningSettings settings);
}
