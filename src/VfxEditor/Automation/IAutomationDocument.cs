using System.Text.Json.Nodes;
using VfxEditor.FileManager;

namespace VfxEditor.Automation {
    public interface IAutomationDocument {
        string AutomationId { get; }
        JsonObject AutomationSummary();
        object AutomationFile { get; }
    }

    public interface IAutomationEditableDocument : IAutomationDocument {
        JsonObject AutomationApply();
    }
}
