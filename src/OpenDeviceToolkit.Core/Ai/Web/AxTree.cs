using System.Text.Json;

namespace OpenDeviceToolkit.Core.Ai.Web;

/// <summary>One usable node from Chrome's accessibility tree.</summary>
public sealed record AxNode(int BackendNodeId, string Name);

/// <summary>
/// Queries the accessibility tree Chrome already builds for screen readers.
/// A site can rename every CSS class and still keep "textbox" and "button: Send"
/// semantics, so these locators survive most cosmetic redesigns. They are a
/// fallback beside the curated selectors, not a replacement: the selectors are
/// faster and more precise while the site has not changed.
/// </summary>
public static class AxTree
{
    /// <summary>Nodes with the given role that are not ignored, disabled or read-only.</summary>
    public static IReadOnlyList<AxNode> UsableNodes(JsonElement root, string role)
    {
        var result = new List<AxNode>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
                continue;

            if (node.TryGetProperty("ignored", out var ignored) && ignored.ValueKind == JsonValueKind.True)
                continue;

            if (!node.TryGetProperty("role", out var roleElement)
                || !roleElement.TryGetProperty("value", out var roleValue)
                || !string.Equals(roleValue.GetString(), role, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!node.TryGetProperty("backendDOMNodeId", out var backend)
                || !backend.TryGetInt32(out var id)
                || id <= 0)
                continue;

            if (node.TryGetProperty("properties", out var properties)
                && properties.ValueKind == JsonValueKind.Array
                && (IsTrue(properties, "disabled") || IsTrue(properties, "readonly")))
                continue;

            var name = node.TryGetProperty("name", out var nameElement)
                       && nameElement.TryGetProperty("value", out var nameValue)
                ? nameValue.GetString() ?? string.Empty
                : string.Empty;

            result.Add(new AxNode(id, name));
        }

        return result;
    }

    /// <summary>
    /// Picks the best match: the first node whose name contains the earliest
    /// listed term. With no terms it returns the last node, because the main
    /// composer on a chat page is normally the last textbox.
    /// </summary>
    public static AxNode? Find(JsonElement root, string role, IReadOnlyList<string>? nameTerms)
    {
        var nodes = UsableNodes(root, role);
        if (nodes.Count == 0)
            return null;

        if (nameTerms is null || nameTerms.Count == 0)
            return nodes[^1];

        foreach (var term in nameTerms)
        {
            var match = nodes.FirstOrDefault(n => n.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return null;
    }

    private static bool IsTrue(JsonElement properties, string name)
    {
        foreach (var property in properties.EnumerateArray())
        {
            if (!property.TryGetProperty("name", out var nameElement)
                || !string.Equals(nameElement.GetString(), name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.TryGetProperty("value", out var value)
                   && value.TryGetProperty("value", out var inner)
                   && inner.ValueKind == JsonValueKind.True;
        }

        return false;
    }
}
