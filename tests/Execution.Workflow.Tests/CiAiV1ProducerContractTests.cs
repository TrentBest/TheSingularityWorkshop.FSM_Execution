using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.CiAi;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiV1ProducerContractTests
{
    [Fact]
    public void ReferencesTheCanonicalProducerOwnedV1Identity()
    {
        Assert.Equal(1, CiWorkflowEvidencePacket.CurrentContractVersion);
        Assert.Equal("ciai.workflow-evidence.v1", CiWorkflowEvidencePacket.CurrentSchema);
    }

    [Fact]
    public void RejectsUnsupportedPacketSchemaBeforeEvidenceCanBeAccepted()
    {
        const string json = """{"contractVersion":1,"schema":"ciai.workflow-evidence.v0","observedRun":{},"provenance":{}}""";
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();

        Assert.Throws<InvalidDataException>(() => CiWorkflowEvidencePacket.FromJson(
            json,
            "TrentBest/TheSingularityWorkshop.FSM_Execution",
            expectedRunId: 1,
            expectedRunAttempt: 1,
            expectedPacketSha256: digest,
            workflowDefinitionTrusted: false));
    }

    [Fact]
    public void RejectsPacketBytesWhenDurableDigestDoesNotMatch()
    {
        const string json = """{"contractVersion":1,"schema":"ciai.workflow-evidence.v1"}""";

        Assert.Throws<InvalidDataException>(() => CiWorkflowEvidencePacket.FromJson(
            json,
            "TrentBest/TheSingularityWorkshop.FSM_Execution",
            expectedRunId: 1,
            expectedRunAttempt: 1,
            expectedPacketSha256: new string('0', 64),
            workflowDefinitionTrusted: false));
    }
}
