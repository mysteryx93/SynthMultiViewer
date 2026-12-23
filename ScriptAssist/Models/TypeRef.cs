namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// An opaque type identifier interpreted by a language profile.
/// </summary>
internal readonly struct TypeRef : IEquatable<TypeRef>
{
    /// <summary>
    /// An unknown type; member completion stays silent.
    /// </summary>
    public static TypeRef Unknown { get; } = new("");

    /// <summary>
    /// The empty path at the start of a statement.
    /// </summary>
    public static TypeRef Root { get; } = new("root");

    /// <summary>
    /// Creates a type with the given profile-specific identifier.
    /// </summary>
    public TypeRef(string id) => _value = id;

    /// <summary>
    /// Captures a callable or class symbol together with its receiver binding.
    /// </summary>
    internal TypeRef(Symbol symbol, bool bound) => _value = new CapturedCallable(symbol, bound);

    /// <summary>
    /// Gets the declaration captured when the expression was bound.
    /// </summary>
    internal Symbol? Callable => (_value as CapturedCallable)?.Symbol;

    /// <summary>
    /// Gets whether the captured callable already has a receiver.
    /// </summary>
    internal bool BoundReceiver => _value is CapturedCallable { Bound: true };

    /// <summary>
    /// Gets the profile-specific identifier. Empty for <see cref="Unknown"/> and <c>default</c>.
    /// </summary>
    public string Id => _value as string ?? (_value is CapturedCallable ? "fn" : "");

    private readonly object? _value;

    /// <summary>
    /// Gets whether the type is unknown.
    /// </summary>
    public bool IsUnknown => !Id.HasValue();

    /// <summary>
    /// Gets whether the type is the statement root.
    /// </summary>
    public bool IsRoot => Id == "root";

    /// <inheritdoc />
    public bool Equals(TypeRef other)
    {
        if (_value is not CapturedCallable left)
        {
            return other._value is not CapturedCallable && string.Equals(Id, other.Id, StringComparison.Ordinal);
        }

        return other._value is CapturedCallable right && left.Bound == right.Bound &&
            SameSignature(left.Symbol, right.Symbol);
    }

    // Two independently resolved declarations can still describe the same callable type.
    private static bool SameSignature(Symbol left, Symbol right) =>
        ReferenceEquals(left, right) ||
        left.Kind == right.Kind && left.Name == right.Name && (left.ReturnType ?? "") == (right.ReturnType ?? "") &&
        (ReferenceEquals(left.Parameters, right.Parameters) ||
            left.Parameters != null && right.Parameters != null && left.Parameters.AsSpan().SequenceEqual(right.Parameters));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TypeRef other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        if (_value is not CapturedCallable captured)
        {
            return StringComparer.Ordinal.GetHashCode(Id);
        }

        var symbol = captured.Symbol;
        var hash = new HashCode();
        hash.Add(captured.Bound);
        hash.Add(symbol.Kind);
        hash.Add(symbol.Name, StringComparer.Ordinal);
        hash.Add(symbol.ReturnType ?? "", StringComparer.Ordinal);
        if (symbol.Parameters != null)
        {
            hash.Add(symbol.Parameters.Length);
            foreach (var parameter in symbol.Parameters)
            {
                hash.Add(parameter, StringComparer.Ordinal);
            }
        }

        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => Id.Length == 0 ? "unknown" : Id;

    /// <summary>
    /// Compares two type references.
    /// </summary>
    public static bool operator ==(TypeRef left, TypeRef right) => left.Equals(right);

    /// <summary>
    /// Compares two type references.
    /// </summary>
    public static bool operator !=(TypeRef left, TypeRef right) => !left.Equals(right);

    private record CapturedCallable(Symbol Symbol, bool Bound);
}
