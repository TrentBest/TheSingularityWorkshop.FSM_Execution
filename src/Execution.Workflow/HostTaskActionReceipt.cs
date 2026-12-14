using System.Globalization;
using System.Text;

namespace TheSingularityWorkshop.Execution;

public enum HostTaskAction
{
    Stop = 1,
    Fail = 2
}

/// <summary>A signed, single-use host authorization for one exact lease-free Blocked task resolution.</summary>
public sealed record HostTaskActionReceipt(
    int SchemaVersion,
    string ReceiptId,
    string Issuer,
    string Principal,
    string TaskId,
    string Repository,
    string CorrelationId,
    long TaskEventSequence,
    WorkTaskStatus PreviousStatus,
    HostTaskAction Action,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    string Signature)
{
    public const int CurrentSchemaVersion = 1;
    public static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(10);

    public HostTaskActionReceipt Validate()
    {
        ValidateText(ReceiptId, nameof(ReceiptId), 128);
        ValidateText(Issuer, nameof(Issuer), 128);
        ValidateText(Principal, nameof(Principal), 128);
        ValidateText(TaskId, nameof(TaskId), 128);
        ValidateText(Repository, nameof(Repository), 256);
        ValidateText(CorrelationId, nameof(CorrelationId), 128);
        ValidateText(Signature, nameof(Signature), 8192);
        var parts = Repository.Split('/');
        if (SchemaVersion != CurrentSchemaVersion || TaskEventSequence <= 0 ||
            parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace) ||
            PreviousStatus != WorkTaskStatus.Blocked ||
            Action is not (HostTaskAction.Stop or HostTaskAction.Fail) ||
            IssuedAt == default || ExpiresAt <= IssuedAt ||
            ExpiresAt - IssuedAt > MaximumLifetime)
            throw new ArgumentException("Host-action receipt schema, scope, action, or validity window is invalid.");
        return this;
    }

    public byte[] GetSigningPayload()
    {
        Validate();
        var fields = new[]
        {
            "execution.host-task-action-receipt.v1",
            SchemaVersion.ToString(CultureInfo.InvariantCulture),
            ReceiptId, Issuer, Principal, TaskId, Repository, CorrelationId,
            TaskEventSequence.ToString(CultureInfo.InvariantCulture),
            ((int)PreviousStatus).ToString(CultureInfo.InvariantCulture),
            ((int)Action).ToString(CultureInfo.InvariantCulture),
            IssuedAt.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture),
            ExpiresAt.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture)
        };
        var payload = new StringBuilder();
        foreach (var field in fields)
            payload.Append(Encoding.UTF8.GetByteCount(field).ToString(CultureInfo.InvariantCulture))
                .Append(':').Append(field).Append('\n');
        return Encoding.UTF8.GetBytes(payload.ToString());
    }

    private static void ValidateText(string value, string parameterName, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength || value.Any(char.IsControl))
            throw new ArgumentException($"Receipt field must contain 1 to {maximumLength} non-control characters.",
                parameterName);
    }
}

public interface IHostTaskActionReceiptVerifier
{
    bool IsTrustedIssuer(string issuer);
    bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature);
}
