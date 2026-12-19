using Mochi.Core.Data;

namespace Mochi.Core.Tools;

public sealed class ToolPolicyService(ToolPolicyStore store)
{
    public ToolPolicyKind GetEffective(ToolDescriptor descriptor) => store.GetOverride(descriptor.Name) ?? descriptor.DefaultPolicy;

    public ToolPolicyKind GetEffective(string toolName)
    {
        var descriptor = ToolCatalog.Find(toolName);
        return store.GetOverride(toolName) ?? descriptor?.DefaultPolicy ?? ToolPolicyKind.Ask;
    }

    public void SetOverride(string toolName, ToolPolicyKind? policy) => store.SetOverride(toolName, policy);
}
