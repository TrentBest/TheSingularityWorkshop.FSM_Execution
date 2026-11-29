using TheSingularityWorkshop.Execution;
using System.Security.Cryptography;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class JsonlQuarantinedDevelopmentGroupStoreTests
{
    private static readonly DateTimeOffset Created = new(2026, 11, 28, 7, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Candidate = [0, 255, 17, 42, 0, 128];

    private static DevelopmentGroupRevision Create(JsonlQuarantinedDevelopmentGroupStore store,
        byte[]? bytes = null) =>
        store.Create("group-1", "revision-1", bytes ?? Candidate, "fsm-serialization/v1",
            "HeadlessAi", "mandate-1", "task-1", "turn-1",
            ["research:sha256:abc", "docs:sha256:def"], Created);

    [Fact]
    public void CandidatePayloadSizeLimitIsEnforcedBeforeJournalOrArtifactWrites()
    {
        var root = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "groups.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var oversized = new byte[16 * 1024 * 1024 + 1];
            var artifactStore = new CountingArtifactStore();

            Assert.Throws<ArgumentOutOfRangeException>(() => store.Create("group-1", "revision-1",
                oversized, "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                Array.Empty<string>(), Created));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.CreateWithSupportingArtifacts(
                "group-1", "revision-1", oversized, "fsm-serialization/v1", "HeadlessAi",
                "mandate-1", "task-1", "turn-1", [new ReadOnlyMemory<byte>([1, 2, 3])],
                Created, artifactStore));
            Assert.Equal(0, artifactStore.PutCount);
            Assert.False(File.Exists(path));

            var first = Create(store);
            Assert.Throws<ArgumentOutOfRangeException>(() => store.AddRevision("group-1", "revision-2",
                oversized, "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-2",
                Array.Empty<string>(), Created.AddMinutes(1)));
            Assert.Equal(1, store.Get("group-1").Revisions.Count);
            Assert.Equal(first.RevisionId, store.Get("group-1").Latest.RevisionId);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpaqueBytesRemainExactAndAreNotAvailableBeforeApproval()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var revision = Create(store);
            Assert.Throws<InvalidOperationException>(() => store.GetApprovedPayload("group-1", "revision-1"));

            var reopened = new JsonlQuarantinedDevelopmentGroupStore(path);
            var persisted = Assert.Single(reopened.Get("group-1").Revisions);
            Assert.Equal(Candidate, persisted.SerializedBytes);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Candidate)).ToLowerInvariant(), persisted.Sha256);
            Assert.Equal(Candidate.Length, persisted.ByteLength);
            Assert.Equal(revision.SupportingMaterialSha256, persisted.SupportingMaterialSha256);
            Assert.Throws<InvalidOperationException>(() => reopened.GetApprovedPayload("group-1", "revision-1"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ApprovalIsBoundToExactRevisionAndSupportingMaterial()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var revision = Create(store);
            Assert.Throws<InvalidOperationException>(() => store.Decide("group-1", "revision-1",
                new string('0', 64), revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Reviewed.", Created.AddMinutes(1)));
            Assert.Throws<InvalidOperationException>(() => store.Decide("group-1", "revision-1",
                revision.Sha256, new string('0', 64),
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Reviewed.", Created.AddMinutes(1)));

            store.Decide("group-1", "revision-1", revision.Sha256, revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Reviewed exact bytes and references.",
                Created.AddMinutes(2));
            var payload = store.GetApprovedPayload("group-1", "revision-1");
            Assert.Equal(Candidate, payload.Bytes);
            Assert.Equal(revision.Sha256, payload.Decision.RevisionSha256);
            Assert.Throws<InvalidOperationException>(() => store.Decide("group-1", "revision-1",
                revision.Sha256, revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Rejected, "human:owner", "Second decision.", Created.AddMinutes(3)));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void RejectionNeverExposesBytesAndAReplacementRevisionNeedsItsOwnDecision()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var first = Create(store);
            store.Decide("group-1", first.RevisionId, first.Sha256, first.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Rejected, "human:owner", "Needs revision.", Created.AddMinutes(1));
            Assert.Throws<InvalidOperationException>(() => store.GetApprovedPayload("group-1", first.RevisionId));

            var second = store.AddRevision("group-1", "revision-2", [9, 8, 7],
                "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-2",
                ["research:sha256:ghi"], Created.AddMinutes(2));
            Assert.Equal(first.RevisionId, second.PreviousRevisionId);
            Assert.Throws<InvalidOperationException>(() => store.GetApprovedPayload("group-1", second.RevisionId));
            Assert.Equal(2, store.Get("group-1").Revisions.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void MaterializationOutcomeRequiresExactApprovalAndSurvivesRestart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var revision = Create(store);
            Assert.Throws<InvalidOperationException>(() => store.RecordMaterializationOutcome(
                "group-1", revision.RevisionId, revision.Sha256, false, "schema-invalid",
                "The owning domain rejected the payload.", Created.AddMinutes(1)));

            store.Decide("group-1", revision.RevisionId, revision.Sha256, revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Approved materialization attempt only.",
                Created.AddMinutes(1));
            store.RecordMaterializationOutcome("group-1", revision.RevisionId, revision.Sha256,
                false, "schema-invalid", "The owning domain rejected the payload.", Created.AddMinutes(2));

            var reopened = new JsonlQuarantinedDevelopmentGroupStore(path);
            var outcome = Assert.Single(reopened.Get("group-1").MaterializationOutcomes);
            Assert.False(outcome.Succeeded);
            Assert.Empty(reopened.Get("group-1").MaterializationOutcomes.Where(x => x.Succeeded));
            Assert.Throws<InvalidOperationException>(() => reopened.RecordMaterializationOutcome(
                "group-1", revision.RevisionId, revision.Sha256, true, "valid",
                "Cannot overwrite prior outcome.", Created.AddMinutes(3)));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void JournalReplayRejectsTamperedOpaquePayload()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            Create(store);
            var json = File.ReadAllText(path);
            var tampered = json.Replace(Convert.ToBase64String(Candidate),
                Convert.ToBase64String([1, 2, 3]), StringComparison.Ordinal);
            Assert.NotEqual(json, tampered);
            File.WriteAllText(path, tampered);
            Assert.Throws<InvalidDataException>(() => new JsonlQuarantinedDevelopmentGroupStore(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ReplayRejectsReviewDecisionWithMissingApprover()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var revision = Create(store);
            store.Decide("group-1", revision.RevisionId, revision.Sha256, revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Reviewed.", Created.AddMinutes(1));
            var journal = File.ReadAllText(path);
            var tampered = journal.Replace("human:owner", "", StringComparison.Ordinal);
            Assert.NotEqual(journal, tampered);
            File.WriteAllText(path, tampered);
            Assert.Throws<InvalidDataException>(() => new JsonlQuarantinedDevelopmentGroupStore(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void ReplayRejectsMaterializationOutcomeWithMissingCode()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var revision = Create(store);
            store.Decide("group-1", revision.RevisionId, revision.Sha256, revision.SupportingMaterialSha256,
                DevelopmentGroupReviewStatus.Approved, "human:owner", "Approved materialization attempt only.",
                Created.AddMinutes(1));
            store.RecordMaterializationOutcome("group-1", revision.RevisionId, revision.Sha256,
                false, "schema-invalid", "The owning domain rejected the payload.", Created.AddMinutes(2));
            var journal = File.ReadAllText(path);
            var tampered = journal.Replace("schema-invalid", "", StringComparison.Ordinal);
            Assert.NotEqual(journal, tampered);
            File.WriteAllText(path, tampered);
            Assert.Throws<InvalidDataException>(() => new JsonlQuarantinedDevelopmentGroupStore(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void CreationRejectsInvalidSupportingReferences()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            Assert.Throws<ArgumentException>(() => store.Create("group-1", "revision-1", Candidate,
                "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                ["invalid\nreference"], Created));
            Assert.Throws<ArgumentException>(() => store.Create("group-1", "revision-1", Candidate,
                "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                [new string('x', 2049)], Created));
            Assert.False(File.Exists(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }


    [Fact]
    public void SupportingArtifactsAreRetainedAndReturnedAsTheExactApprovedBundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"adp-artifacts-{Guid.NewGuid():N}");
        var journal = Path.Combine(root, "groups.jsonl");
        try
        {
            var artifactStore = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(root, "objects"));
            var research = System.Text.Encoding.UTF8.GetBytes("Research snapshot v1");
            var design = System.Text.Encoding.UTF8.GetBytes("Design notes v1");
            var store = new JsonlQuarantinedDevelopmentGroupStore(journal);
            var revision = store.CreateWithSupportingArtifacts("group-1", "revision-1", Candidate,
                "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                [new ReadOnlyMemory<byte>(research), new ReadOnlyMemory<byte>(design)],
                Created, artifactStore);

            Assert.Equal(2, revision.SupportingReferences.Count);
            Assert.All(revision.SupportingReferences, reference =>
                Assert.StartsWith("artifact:sha256:", reference));

            store.Decide("group-1", revision.RevisionId, revision.Sha256,
                revision.SupportingMaterialSha256, DevelopmentGroupReviewStatus.Approved,
                "human:owner", "Reviewed exact candidate and retained supporting bytes.", Created.AddMinutes(1));

            var reopened = new JsonlQuarantinedDevelopmentGroupStore(journal);
            var bundle = reopened.GetApprovedReviewBundle("group-1", revision.RevisionId, artifactStore);
            Assert.Equal(Candidate, bundle.Candidate.Bytes);
            Assert.Equal(2, bundle.SupportingArtifacts.Count);
            Assert.Contains(bundle.SupportingArtifacts.Values, bytes => bytes.SequenceEqual(research));
            Assert.Contains(bundle.SupportingArtifacts.Values, bytes => bytes.SequenceEqual(design));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MissingOrCorruptSupportingArtifactMakesApprovedBundleUnavailable()
    {
        var root = Path.Combine(Path.GetTempPath(), $"adp-artifacts-{Guid.NewGuid():N}");
        var journal = Path.Combine(root, "groups.jsonl");
        try
        {
            var artifactStore = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(root, "objects"));
            var research = System.Text.Encoding.UTF8.GetBytes("Immutable research");
            var store = new JsonlQuarantinedDevelopmentGroupStore(journal);
            var revision = store.CreateWithSupportingArtifacts("group-1", "revision-1", Candidate,
                "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                [new ReadOnlyMemory<byte>(research)], Created, artifactStore);
            store.Decide("group-1", revision.RevisionId, revision.Sha256,
                revision.SupportingMaterialSha256, DevelopmentGroupReviewStatus.Approved,
                "human:owner", "Reviewed.", Created.AddMinutes(1));

            var digest = revision.SupportingReferences.Single()["artifact:sha256:".Length..];
            var objectPath = Path.Combine(Path.Combine(root, "objects"), digest[..2], digest[2..]);
            var reopened = new JsonlQuarantinedDevelopmentGroupStore(journal);
            File.Delete(objectPath);
            Assert.Throws<FileNotFoundException>(() =>
                reopened.GetApprovedReviewBundle("group-1", revision.RevisionId, artifactStore));

            File.WriteAllBytes(objectPath, [1, 2, 3]);
            Assert.Throws<InvalidDataException>(() =>
                reopened.GetApprovedReviewBundle("group-1", revision.RevisionId, artifactStore));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public void SupportingArtifactStoreRejectsOversizedObjectsAndCorruptExistingObjects()
    {
        var root = Path.Combine(Path.GetTempPath(), $"adp-artifacts-{Guid.NewGuid():N}");
        try
        {
            var store = new FileSystemQuarantinedSupportingArtifactStore(root, maximumArtifactBytes: 4);
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Put([1, 2, 3, 4, 5]));

            var digest = store.Put([1, 2, 3, 4]);
            var objectPath = Path.Combine(root, digest[..2], digest[2..]);
            File.WriteAllBytes(objectPath, [9, 9, 9, 9]);
            Assert.Throws<InvalidDataException>(() => store.Put([1, 2, 3, 4]));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public void SupportingArtifactCountLimitIsEnforcedBeforeTheExcessObjectIsStored()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var artifactStore = new CountingArtifactStore();
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            var artifacts = Enumerable.Range(0, 257)
                .Select(index => new ReadOnlyMemory<byte>([(byte)(index % 251)]))
                .ToArray();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                store.CreateWithSupportingArtifacts("group-1", "revision-1", Candidate,
                    "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                    artifacts, Created, artifactStore));
            Assert.Equal(256, artifactStore.PutCount);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void SupportingArtifactIngressRejectsMalformedDigestFromCustomStore()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adp-quarantine-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new JsonlQuarantinedDevelopmentGroupStore(path);
            Assert.Throws<ArgumentException>(() =>
                store.CreateWithSupportingArtifacts("group-1", "revision-1", Candidate,
                    "fsm-serialization/v1", "HeadlessAi", "mandate-1", "task-1", "turn-1",
                    [new ReadOnlyMemory<byte>([1, 2, 3])], Created,
                    new FixedDigestArtifactStore("not-a-sha256")));
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class CountingArtifactStore : IQuarantinedSupportingArtifactStore
    {
        public int PutCount { get; private set; }

        public string Put(ReadOnlySpan<byte> content)
        {
            PutCount++;
            return Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        }

        public byte[] Get(string sha256) => throw new NotSupportedException();
    }

    private sealed class FixedDigestArtifactStore(string digest) : IQuarantinedSupportingArtifactStore
    {
        public string Put(ReadOnlySpan<byte> content) => digest;
        public byte[] Get(string sha256) => throw new NotSupportedException();
    }

}
