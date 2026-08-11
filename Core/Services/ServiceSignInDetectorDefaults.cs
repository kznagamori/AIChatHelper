using AIChatHelper.Models;

namespace AIChatHelper.Core.Services;

/// <summary>
/// サインイン状態検出で使用する既定のサービス設定を生成します。
/// </summary>
internal static class ServiceSignInDetectorDefaults
{
	/// <summary>
	/// Geminiが未ログイン状態のbodyへ付与するセマンティックな状態セレクターです。
	/// </summary>
	internal const string GeminiSignedOutStateSelector = "body.viewer-signed-out";

	private const string GeminiServiceName = "Gemini";
	private const string GeminiHostPattern = "gemini.google.com";
	private static readonly string[] LegacyGeminiSignedOutSelectors =
	{
		"a[href*=\"accounts.google.com/ServiceLogin\"]",
		"a[href*=\"accounts.google.com/v3/signin\"]"
	};

	/// <summary>
	/// ChatGPT、Gemini、Claude の既定検出設定を新しいオブジェクトとして生成します。
	/// </summary>
	/// <returns>呼出し元で安全に編集できるサービス別検出設定。</returns>
	internal static List<ServiceSignInDetectorSettings> Create()
	{
		// 2026-08-12 時点の匿名アクセス画面で確認できる URL と安定属性を優先する。
		return new List<ServiceSignInDetectorSettings>
		{
			new()
			{
				ServiceName = "ChatGPT",
				HostPatterns = new List<string> { "chatgpt.com", "chat.openai.com" },
				SignedOutPathPrefixes = new List<string> { "/auth/login", "/auth/signup" },
				SignedOutSelectors = new List<string>
				{
					"[data-testid=\"login-button\"]",
					"a[href^=\"/auth/login\"]"
				},
				SignedInSelectors = new List<string>
				{
					"[data-testid=\"profile-button\"]",
					"[data-testid=\"account-menu-button\"]"
				}
			},
			new()
			{
				ServiceName = GeminiServiceName,
				HostPatterns = new List<string> { GeminiHostPattern },
				SignedOutSelectors = new List<string>
				{
					GeminiSignedOutStateSelector,
					LegacyGeminiSignedOutSelectors[0],
					LegacyGeminiSignedOutSelectors[1]
				},
				SignedInSelectors = new List<string>
				{
					"a[aria-label*=\"Google Account\"]",
					"a[aria-label*=\"Google アカウント\"]",
					"button[aria-label*=\"Google Account\"]",
					"button[aria-label*=\"Google アカウント\"]"
				}
			},
			new()
			{
				ServiceName = "Claude",
				HostPatterns = new List<string> { "claude.ai" },
				SignedOutPathPrefixes = new List<string> { "/login", "/signup" },
				SignedOutSelectors = new List<string>
				{
					"a[href^=\"/login\"]",
					"form input[type=\"email\"]"
				},
				SignedInSelectors = new List<string>
				{
					"[data-testid=\"user-menu-button\"]",
					"[data-testid=\"user-menu\"]"
				}
			}
		};
	}

	/// <summary>
	/// 製品が以前出力したGeminiの既定設定だけを、現在の未ログイン状態セレクターへ移行します。
	/// </summary>
	/// <param name="detector">検証と正規化を完了したサービス別検出設定。</param>
	/// <returns>旧既定設定を移行した場合は <see langword="true"/>。</returns>
	internal static bool TryUpgradeLegacyGeminiDetector(ServiceSignInDetectorSettings detector)
	{
		ArgumentNullException.ThrowIfNull(detector);

		if (!string.Equals(detector.ServiceName, GeminiServiceName, StringComparison.OrdinalIgnoreCase) ||
			detector.HostPatterns.Count != 1 ||
			!string.Equals(detector.HostPatterns[0], GeminiHostPattern, StringComparison.OrdinalIgnoreCase) ||
			detector.SignedOutPathPrefixes.Count != 0 ||
			!detector.SignedOutSelectors.SequenceEqual(LegacyGeminiSignedOutSelectors, StringComparer.Ordinal))
		{
			return false;
		}

		detector.SignedOutSelectors.Insert(0, GeminiSignedOutStateSelector);
		return true;
	}
}
