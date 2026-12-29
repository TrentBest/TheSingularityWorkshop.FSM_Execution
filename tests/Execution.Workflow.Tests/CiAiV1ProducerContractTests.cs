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
    private static CiWorkflowProvenanceRecord Provenance()
    {
        const string json = """
            {
              "schema":"ciai.workflow-provenance.v1",
              "repository":"TrentBest/TheSingularityWorkshop.FSM_Execution",
              "runId":42,
              "runAttempt":1,
              "workflow":{
                "ref":"TrentBest/TheSingularityWorkshop.FSM_Execution/.github/workflows/build.yml@refs/heads/development",
                "sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
              },
              "event":{
                "name":"workflow_dispatch",
                "ref":"refs/heads/work/task-1",
                "sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                "pullRequest":null
              },
              "checkout":{
                "ref":"refs/heads/work/task-1",
                "sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
              }
            }
            """;
        var bytes = Encoding.UTF8.GetBytes(json);
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return CiWorkflowProvenanceRecord.ParseAndValidate(
            bytes, "TrentBest/TheSingularityWorkshop.FSM_Execution", 42, 1, digest);
    }

    [Fact]
    public void HostPolicyIssuesPositiveTrustDecisionForMatchingWorkflowContent()
    {
        var provenance = Provenance();
        var workflowBytes = Encoding.UTF8.GetBytes("name: Build\\non: workflow_dispatch\\njobs: {}\\n");
        var policy = new CiWorkflowDefinitionTrustPolicy(
            provenance.Repository, provenance.WorkflowPath,
            "refs/heads/development", new string('c', 40));

        var decision = policy.Evaluate(provenance, workflowBytes, workflowBytes);

        Assert.True(decision.IsTrusted);
        Assert.Equal("workflow-definition.matches-approved-protected-content", decision.ReasonCode);
        Assert.True(decision.IsFor(provenance));
    }

    [Fact]
    public void HostPolicyRejectsChangedWorkflowContentAndBindsDecisionToProvenance()
    {
        var provenance = Provenance();
        var observed = Encoding.UTF8.GetBytes("name: Build\\njobs: {}\\n");
        var approved = Encoding.UTF8.GetBytes("name: Approved Build\\njobs: {}\\n");
        var policy = new CiWorkflowDefinitionTrustPolicy(
            provenance.Repository, provenance.WorkflowPath,
            "refs/heads/development", new string('c', 40));

        var decision = policy.Evaluate(provenance, observed, approved);

        Assert.False(decision.IsTrusted);
        Assert.Equal("workflow-definition.content-mismatch", decision.ReasonCode);
        Assert.True(decision.IsFor(provenance));
        var otherProvenance = CiWorkflowDefinitionTrustPolicyForDifferentSha(provenance);
        Assert.False(decision.IsFor(otherProvenance));
    }

    private static CiWorkflowProvenanceRecord CiWorkflowDefinitionTrustPolicyForDifferentSha(
        CiWorkflowProvenanceRecord provenance)
    {
        const string json = """
            {
              "schema":"ciai.workflow-provenance.v1",
              "repository":"TrentBest/TheSingularityWorkshop.FSM_Execution",
              "runId":42,
              "runAttempt":1,
              "workflow":{
                "ref":"TrentBest/TheSingularityWorkshop.FSM_Execution/.github/workflows/build.yml@refs/heads/development",
                "sha":"dddddddddddddddddddddddddddddddddddddddd"
              },
              "event":{
                "name":"workflow_dispatch",
                "ref":"refs/heads/work/task-1",
                "sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                "pullRequest":null
              },
              "checkout":{
                "ref":"refs/heads/work/task-1",
                "sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
              }
            }
            """;
        var bytes = Encoding.UTF8.GetBytes(json);
        return CiWorkflowProvenanceRecord.ParseAndValidate(
            bytes, provenance.Repository, 42, 1,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

}
