namespace DevKit.Core.Config;

/// <summary>
/// The variables that <see cref="JsonSubstitution"/> writes into configuration files, usually every environment
/// variable of the process, arranged by the keys they name.
/// </summary>
/// <remarks>
/// <para>
/// A variable's name is a key path. It is split into keys at <c>.</c> (as in microsoft/variable-substitution),
/// <c>__</c> (as .NET reads environment variables) and <c>:</c> (as .NET writes configuration keys), so
/// <c>ConnectionStrings.Default</c>, <c>ConnectionStrings__Default</c> and <c>ConnectionStrings:Default</c> all name the
/// key <c>Default</c> inside <c>ConnectionStrings</c>, and <c>Items.0.Name</c> names <c>Name</c> in the first item of the
/// array <c>Items</c>. Keys are compared case-sensitively, as microsoft/variable-substitution compares them.
/// </para>
/// <para>
/// As in that action, names that start with <c>runner.</c>, <c>system.</c>, <c>common.</c> (with any of the separators,
/// in any case) or <c>azure_http_user_agent</c> are ignored: they are variables that CI systems set for themselves.
/// </para>
/// </remarks>
public sealed class SubstitutionVariables
{
    private static readonly string[] s_reservedPrefixes = ["runner", "system", "common"];

    private SubstitutionVariables(VariableNode root, int count)
    {
        Root = root;
        Count = count;
    }

    /// <summary>Gets the number of variables that can be substituted; ignored names are not counted.</summary>
    public int Count { get; }

    /// <summary>Gets the root of the tree of keys: one node per key, holding the variables that name it.</summary>
    internal VariableNode Root { get; }

    /// <summary>Arranges <paramref name="variables"/> (names and values) by the keys they name.</summary>
    public static SubstitutionVariables Create(IEnumerable<KeyValuePair<string, string>> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        var root = new VariableNode();
        var count = 0;

        // In name order, so that the result never depends on the order the operating system lists them in.
        foreach (var (name, value) in variables.OrderBy(variable => variable.Key, StringComparer.Ordinal))
        {
            if (IsIgnored(name))
            {
                continue;
            }

            var node = root;
            foreach (var key in SplitKeyPath(name))
            {
                node = node.GetOrAddChild(key);
            }

            node.AddVariable(name, value);
            count++;
        }

        return new SubstitutionVariables(root, count);
    }

    /// <summary>
    /// Splits a variable name or a configuration key into keys at every <c>.</c>, <c>:</c> and <c>__</c>, from left to
    /// right: <c>a___b</c> is <c>a</c> and <c>_b</c>, as .NET reads it.
    /// </summary>
    public static IReadOnlyList<string> SplitKeyPath(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var keys = new List<string>();
        var start = 0;
        for (var i = 0; i < name.Length; i++)
        {
            var separator = name[i] is '.' or ':' ? 1 : name[i] == '_' && i + 1 < name.Length && name[i + 1] == '_' ? 2 : 0;
            if (separator > 0)
            {
                keys.Add(name[start..i]);
                i += separator - 1;
                start = i + 1;
            }
        }

        keys.Add(name[start..]);
        return keys;
    }

    /// <summary>
    /// Gets whether a variable is one that CI systems set for themselves, which microsoft/variable-substitution never
    /// substitutes: a name in the <c>runner</c>, <c>system</c> or <c>common</c> namespace, such as <c>system.debug</c>,
    /// or one that starts with <c>azure_http_user_agent</c>. Case is ignored.
    /// </summary>
    public static bool IsIgnored(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.StartsWith("azure_http_user_agent", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var keys = SplitKeyPath(name);
        return keys.Count > 1 && s_reservedPrefixes.Contains(keys[0], StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>One key in the tree of <see cref="SubstitutionVariables"/>: the keys below it, and the variables that name it.</summary>
internal sealed class VariableNode
{
    private readonly Dictionary<string, VariableNode> _children = new(StringComparer.Ordinal);
    private List<KeyValuePair<string, string>>? _variables;

    /// <summary>Gets whether a variable names this key; it then replaces the key's whole value, children included.</summary>
    public bool IsVariable => _variables is not null;

    /// <summary>Gets the variables that name this key, in name order: usually one.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Variables => _variables ?? [];

    /// <summary>Follows <paramref name="keys"/> down from this node.</summary>
    /// <returns>The node they lead to, or <see langword="null"/> if no variable names that key or a key inside it.</returns>
    public VariableNode? Find(IReadOnlyList<string> keys)
    {
        var node = this;
        foreach (var key in keys)
        {
            if (!node._children.TryGetValue(key, out node))
            {
                return null;
            }
        }

        return node;
    }

    public VariableNode GetOrAddChild(string key)
    {
        if (!_children.TryGetValue(key, out var child))
        {
            child = new VariableNode();
            _children.Add(key, child);
        }

        return child;
    }

    public void AddVariable(string name, string value) => (_variables ??= []).Add(new KeyValuePair<string, string>(name, value));
}
