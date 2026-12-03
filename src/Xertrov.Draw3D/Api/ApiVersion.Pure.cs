namespace Xertrov.Draw3D.Api;

/// <summary>The version of the public API. Within major 1 the API only grows (new types, members, overloads and enum
///     values); check <c>ApiMajor == 1 &amp;&amp; ApiMinor &gt;= N</c> for the members you use.</summary>
public static class ApiVersion {
    /// <summary>Changes only on a breaking change.</summary>
    public const int Major = 1;
    /// <summary>Grows with every release that adds to the API.</summary>
    public const int Minor = 0;
    /// <summary>"Major.Minor".</summary>
    public static string Text => $"{Major}.{Minor}";
}
