using System.Text.Json;
using AIChatHelper.Core.Helper;
using AIChatHelper.Models;
using Microsoft.Web.WebView2.Core;

namespace AIChatHelper.Core.Services;

/// <summary>
/// 登録サイト内の URL と表示中の DOM 要素から、チャットサービスのサインイン状態を判定します。
/// </summary>
public sealed class ServiceSignInDetector : IServiceSignInDetector
{
	private static readonly JsonSerializerOptions ScriptJsonOptions = new()
	{
		PropertyNameCaseInsensitive = true
	};

	/// <inheritdoc />
	public async Task<ServiceSignInDetectionResult> DetectAsync(
		CoreWebView2 coreWebView,
		ChatSite registeredSite,
		SignInWarningSettings settings)
	{
		ArgumentNullException.ThrowIfNull(coreWebView);
		ArgumentNullException.ThrowIfNull(registeredSite);
		ArgumentNullException.ThrowIfNull(settings);

		try
		{
			if (!Uri.TryCreate(coreWebView.Source, UriKind.Absolute, out var currentUri) ||
				!ChatTabUrlPolicy.IsAllowedForRegisteredSite(registeredSite, currentUri))
			{
				return ServiceSignInDetectionResult.Unknown("OutsideRegisteredSite");
			}

			var detector = FindDetector(currentUri, settings.ServiceDetectors);
			if (detector == null)
			{
				return ServiceSignInDetectionResult.Unknown("UnsupportedService");
			}

			var pathIndex = FindSignedOutPathIndex(currentUri.AbsolutePath, detector.SignedOutPathPrefixes);
			if (pathIndex >= 0)
			{
				return new ServiceSignInDetectionResult
				{
					Status = ServiceSignInStatus.SignedOut,
					ServiceName = detector.ServiceName,
					EvidenceType = ServiceSignInEvidenceType.SignedOutPath,
					MatchedRuleIndex = pathIndex,
					Reason = "SignedOutPathMatched"
				};
			}

			var script = BuildDomDetectionScript(
				detector.SignedOutSelectors,
				detector.SignedInSelectors);
			var rawResult = await coreWebView.ExecuteScriptAsync(script);
			var domResult = DeserializeDomResult(rawResult);
			if (domResult == null || !domResult.Ready)
			{
				return ServiceSignInDetectionResult.Unknown("DocumentNotReady", detector.ServiceName);
			}

			if (domResult.SignedOutIndex >= 0 && domResult.SignedInIndex >= 0)
			{
				return ServiceSignInDetectionResult.Unknown("ConflictingDomEvidence", detector.ServiceName);
			}

			if (domResult.SignedOutIndex >= 0)
			{
				return new ServiceSignInDetectionResult
				{
					Status = ServiceSignInStatus.SignedOut,
					ServiceName = detector.ServiceName,
					EvidenceType = ServiceSignInEvidenceType.SignedOutSelector,
					MatchedRuleIndex = domResult.SignedOutIndex,
					Reason = "SignedOutSelectorMatched"
				};
			}

			if (domResult.SignedInIndex >= 0)
			{
				return new ServiceSignInDetectionResult
				{
					Status = ServiceSignInStatus.SignedIn,
					ServiceName = detector.ServiceName,
					EvidenceType = ServiceSignInEvidenceType.SignedInSelector,
					MatchedRuleIndex = domResult.SignedInIndex,
					Reason = "SignedInSelectorMatched"
				};
			}

			return ServiceSignInDetectionResult.Unknown("NoDomEvidence", detector.ServiceName);
		}
		catch (ObjectDisposedException)
		{
			return ServiceSignInDetectionResult.Unknown("WebViewDisposed");
		}
		catch (InvalidOperationException)
		{
			return ServiceSignInDetectionResult.Unknown("WebViewUnavailable");
		}
		catch (JsonException)
		{
			return ServiceSignInDetectionResult.Unknown("InvalidScriptResult");
		}
		catch (Exception)
		{
			// サービス側 DOM の予期しない変更は判定不能として扱い、利用者の操作を妨げない。
			return ServiceSignInDetectionResult.Unknown("DetectionFailed");
		}
	}

	private static ServiceSignInDetectorSettings? FindDetector(
		Uri currentUri,
		IEnumerable<ServiceSignInDetectorSettings>? detectors)
	{
		var currentHost = NormalizeHost(currentUri.IdnHost);
		foreach (var detector in detectors ?? Enumerable.Empty<ServiceSignInDetectorSettings>())
		{
			if ((detector.HostPatterns ?? new List<string>()).Any(pattern =>
				IsSameHostOrSubdomain(currentHost, NormalizeHost(pattern))))
			{
				return detector;
			}
		}

		return null;
	}

	private static int FindSignedOutPathIndex(string path, IReadOnlyList<string>? prefixes)
	{
		if (prefixes == null)
		{
			return -1;
		}

		for (var index = 0; index < prefixes.Count; index++)
		{
			var prefix = (prefixes[index] ?? string.Empty).TrimEnd('/');
			if (prefix.Length == 0)
			{
				continue;
			}

			if (string.Equals(path, prefix, StringComparison.OrdinalIgnoreCase) ||
				path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
			{
				return index;
			}
		}

		return -1;
	}

	private static bool IsSameHostOrSubdomain(string currentHost, string pattern)
	{
		return currentHost.Length > 0 &&
			pattern.Length > 0 &&
			(string.Equals(currentHost, pattern, StringComparison.OrdinalIgnoreCase) ||
			 currentHost.EndsWith('.' + pattern, StringComparison.OrdinalIgnoreCase));
	}

	private static string NormalizeHost(string? value)
	{
		return (value ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
	}

	private static string BuildDomDetectionScript(
		IEnumerable<string>? signedOutSelectors,
		IEnumerable<string>? signedInSelectors)
	{
		var signedOutJson = JsonSerializer.Serialize(signedOutSelectors ?? Enumerable.Empty<string>());
		var signedInJson = JsonSerializer.Serialize(signedInSelectors ?? Enumerable.Empty<string>());

		return $$"""
			(() => {
			    const signedOutSelectors = {{signedOutJson}};
			    const signedInSelectors = {{signedInJson}};
			    const ready = document.readyState === 'interactive' || document.readyState === 'complete';
			    if (!ready) {
			        return { ready: false, signedOutIndex: -1, signedInIndex: -1 };
			    }

			    const roots = [document];
			    for (let rootIndex = 0; rootIndex < roots.length; rootIndex++) {
			        const root = roots[rootIndex];
			        for (const element of root.querySelectorAll('*')) {
			            if (element.shadowRoot) {
			                roots.push(element.shadowRoot);
			            }
			        }
			    }

			    const composedParent = element => {
			        if (element.parentElement) {
			            return element.parentElement;
			        }

			        const root = element.getRootNode();
			        return root instanceof ShadowRoot ? root.host : null;
			    };

			    const isVisible = element => {
			        if (!element || !element.isConnected) {
			            return false;
			        }

			        for (let current = element; current; current = composedParent(current)) {
			            if (current.getAttribute('aria-hidden') === 'true') {
			                return false;
			            }

			            const style = window.getComputedStyle(current);
			            if (style.display === 'none' ||
			                style.visibility === 'hidden' ||
			                style.visibility === 'collapse' ||
			                Number.parseFloat(style.opacity) === 0) {
			                return false;
			            }
			        }

			        const rect = element.getBoundingClientRect();
			        return element.getClientRects().length > 0 && rect.width > 0 && rect.height > 0;
			    };

			    const findVisibleSelectorIndex = selectors => {
			        for (let selectorIndex = 0; selectorIndex < selectors.length; selectorIndex++) {
			            const selector = selectors[selectorIndex];
			            let invalidSelector = false;
			            for (const root of roots) {
			                let elements;
			                try {
			                    elements = root.querySelectorAll(selector);
			                } catch {
			                    invalidSelector = true;
			                    break;
			                }

			                for (const element of elements) {
			                    if (isVisible(element)) {
			                        return selectorIndex;
			                    }
			                }
			            }

			            if (invalidSelector) {
			                continue;
			            }
			        }

			        return -1;
			    };

			    return {
			        ready: true,
			        signedOutIndex: findVisibleSelectorIndex(signedOutSelectors),
			        signedInIndex: findVisibleSelectorIndex(signedInSelectors)
			    };
			})();
			""";
	}

	private static DomDetectionResult? DeserializeDomResult(string? rawResult)
	{
		if (string.IsNullOrWhiteSpace(rawResult) || rawResult == "null")
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize<DomDetectionResult>(rawResult, ScriptJsonOptions);
		}
		catch (JsonException)
		{
			var decoded = JsonSerializer.Deserialize<string>(rawResult, ScriptJsonOptions);
			return string.IsNullOrWhiteSpace(decoded)
				? null
				: JsonSerializer.Deserialize<DomDetectionResult>(decoded, ScriptJsonOptions);
		}
	}

	private sealed class DomDetectionResult
	{
		public bool Ready { get; set; }
		public int SignedOutIndex { get; set; } = -1;
		public int SignedInIndex { get; set; } = -1;
	}
}
