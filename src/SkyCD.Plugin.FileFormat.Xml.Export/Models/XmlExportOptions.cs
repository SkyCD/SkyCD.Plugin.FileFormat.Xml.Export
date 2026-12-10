using System.Collections.Generic;

namespace SkyCD.Plugin.FileFormat.Xml.Export.Models;

/// <summary>
/// Document-level settings for both XML export formats.
/// </summary>
public sealed record XmlExportOptions
{
    /// <summary>
    /// Gets the catalog name written to the root <c>Name</c> (hierarchical) or
    /// <c>Database</c> (flat list) attribute. Defaults to the output file name
    /// without extension, else <c>Catalog</c>.
    /// </summary>
    public string? DatabaseName { get; init; }

    /// <summary>
    /// Gets the optional XSL stylesheet reference. Must be a bare relative
    /// <c>.xsl</c> file name: no directories, no absolute paths, no traversal.
    /// </summary>
    public string? Stylesheet { get; init; }

    /// <summary>
    /// Gets the selected flat-list columns in exact export order. Resolved
    /// case-insensitively against row keys with canonical renames
    /// (<c>name</c> to <c>Name</c>, <c>size</c>/<c>sizeBytes</c> to
    /// <c>Size</c>, date keys to <c>Modified</c>). Flat-list profile only;
    /// when null, every non-structural row key exports in row order.
    /// </summary>
    public IReadOnlyList<string>? Columns { get; init; }
}
