namespace AIChatHelper.Models;

/// <summary>
/// チャットサービスのサインイン判定結果を表します。
/// </summary>
public enum ServiceSignInStatus
{
	Unknown,
	SignedIn,
	SignedOut
}

/// <summary>
/// サインイン状態を判断した根拠の種類を表します。
/// </summary>
public enum ServiceSignInEvidenceType
{
	None,
	SignedOutPath,
	SignedOutSelector,
	SignedInSelector
}

/// <summary>
/// サインイン状態と、機密情報を含まない判定根拠を保持します。
/// </summary>
public sealed class ServiceSignInDetectionResult
{
	public ServiceSignInStatus Status { get; init; } = ServiceSignInStatus.Unknown;
	public string ServiceName { get; init; } = string.Empty;
	public ServiceSignInEvidenceType EvidenceType { get; init; } = ServiceSignInEvidenceType.None;
	public int MatchedRuleIndex { get; init; } = -1;
	public string Reason { get; init; } = string.Empty;

	/// <summary>
	/// 判定不能を表す結果を生成します。
	/// </summary>
	public static ServiceSignInDetectionResult Unknown(string reason, string serviceName = "")
	{
		return new ServiceSignInDetectionResult
		{
			ServiceName = serviceName,
			Reason = reason
		};
	}
}
