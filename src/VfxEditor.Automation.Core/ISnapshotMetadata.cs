using System.Text.Json.Nodes;

namespace VfxEditor.Automation;

/// <summary>Explicit, read-only metadata providers implemented by trusted parsed data types.</summary>
public interface ISnapshotMetadata {
    JsonObject GetSnapshotMetadata();
}
