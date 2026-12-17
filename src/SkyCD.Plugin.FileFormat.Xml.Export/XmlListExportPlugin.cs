using SkyCD.SDK.Services;
using SkyCD.Plugin.FileFormat.Xml.Export.Export;
using SkyCD.Plugin.FileFormat.Xml.Export.Models;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Xml;
using System;

namespace SkyCD.Plugin.FileFormat.Xml.Export;

/// <summary>
/// Export-only flat-list XML writer (format id <c>skycd-xml-list</c>).
/// Writes the current list/result set as an <c>ItemList</c> document whose
/// <c>Item</c> children follow the user's selected column order. Display labels
/// normalize to valid XML element names; the original label travels in a
/// <c>Label</c> attribute whenever normalization changes it. Items stream through
/// an <see cref="XmlWriter"/> so large result sets are never buffered as XML.
/// </summary>
public sealed class XmlListExportPlugin : IFileExporter
{

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-xml-list",
            DisplayName: "SkyCD XML List Export",
            Extensions: [".xml"],
            MimeTypes: ["application/xml", "text/xml"],
            CanRead: false,
            CanWrite: true);

    public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
        ICatalogReadRepository catalog,
        CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        var entries = await records.Select(static record => new FileFormatDataLossEntry(record.Id, record.ParentId,
                record.Name, record.Kind.ToString(), record.Size, record.Status,
                record.Properties.ToDictionary(static pair => pair.Key, static _ => (string?)null)))
            .ToArrayAsync(cancellationToken);
        var request = new FileFormatDataLossRequest(SupportedFormat.FormatId, fileName, entries, [], "en");
        var items = FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size |
            FileFormatEntryFieldSupport.Status | FileFormatEntryFieldSupport.Properties);
        return items;
    }

    public Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
        IReadOnlyDictionary<string, object?>? metadata = null, CancellationToken cancellationToken = default) =>
        WriteAsync(destinationPath, catalog, new XmlExportOptions(), cancellationToken);

    /// <summary>Writes the flat XML document using the selected settings.</summary>
    public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
        XmlExportOptions export,
        CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var databaseName = XmlExportRules.ResolveDatabaseName(export.DatabaseName, Path.GetFileName(destinationPath), "(database)");
        var stylesheet = XmlExportRules.ValidateStylesheet("(database)", export.Stylesheet);
        var columns = export.Columns is { Count: > 0 } selected ? selected.ToArray() : null;

        long bytesWritten;
        await using (var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write,
                         FileShare.None, bufferSize: 4096, useAsync: true))
        {
            await using var writer = XmlExportRules.CreateWriter(output);
            await XmlExportRules.WriteHeaderAsync(writer, stylesheet);
            await writer.WriteStartElementAsync(null, "ItemList", null);
            await writer.WriteAttributeStringAsync(null, "Database", null, databaseName);

            var written = 0;
            await foreach (var record in records.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await WriteItemAsync(writer, XmlExportRules.ProjectRecord(record), columns, written++);
            }

            await writer.WriteEndElementAsync();
            await writer.FlushAsync();
            await output.FlushAsync(cancellationToken);
            bytesWritten = output.Length;
        }

        return bytesWritten;
    }

    private static async Task WriteItemAsync(XmlWriter writer, Dictionary<string, object?> row,
        IReadOnlyList<string>? columns, int index)
    {
        var identity = DescribeRow(row, index);
        row = XmlExportRules.ExpandProperties(row);
        var type = XmlExportRules.MapKindType(identity, XmlExportRules.GetValue(row, "kind"));

        await writer.WriteStartElementAsync(null, "Item", null);
        await writer.WriteAttributeStringAsync(null, "Type", null, type);

        if (columns is not null)
        {
            foreach (var column in columns)
            {
                await WriteColumnAsync(writer, row, identity, column);
            }
        }
        else
        {
            var wroteSize = false;
            foreach (var (key, _) in row)
            {
                if (XmlExportRules.IsStructuralListKey(key))
                {
                    continue;
                }

                if (XmlExportRules.IsSizeKey(key))
                {
                    if (wroteSize)
                    {
                        continue;
                    }

                    wroteSize = true;
                }

                await WriteColumnAsync(writer, row, identity, key);
            }
        }

        await writer.WriteEndElementAsync();
    }

    private static async Task WriteColumnAsync(XmlWriter writer, Dictionary<string, object?> row,
        string identity, string column)
    {
        var element = ResolveElementName(column, out var canonical);
        var raw = ResolveColumnValue(row, column, canonical);
        string? text;

        if (canonical is not null && XmlExportRules.IsSizeKey(canonical))
        {
            text = XmlExportRules.FormatSize(identity, column, raw).ToString(CultureInfo.InvariantCulture);
        }
        else if (canonical is not null && XmlExportRules.IsDateKey(canonical))
        {
            text = XmlExportRules.FormatTimestamp(identity, column, raw);
        }
        else
        {
            text = raw;
        }

        if (text is null)
        {
            text = string.Empty;
        }

        XmlExportRules.ValidateText(identity, column, text);
        await writer.WriteStartElementAsync(null, element, null);
        if (canonical is null && !element.Equals(column, StringComparison.Ordinal))
        {
            XmlExportRules.ValidateText(identity, column, column);
            await writer.WriteAttributeStringAsync(null, "Label", null, column);
        }

        if (text.Length > 0)
        {
            await writer.WriteStringAsync(text);
        }

        await writer.WriteEndElementAsync();
    }

    private static string ResolveElementName(string column, out string? canonical)
    {
        if (column.Equals("name", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "name";
            return "Name";
        }

        if (XmlExportRules.IsSizeKey(column))
        {
            canonical = "size";
            return "Size";
        }

        if (XmlExportRules.IsDateKey(column))
        {
            canonical = "modified";
            return "Modified";
        }

        canonical = null;
        return XmlExportRules.NormalizeElementName(column, out _);
    }

    private static string? ResolveColumnValue(Dictionary<string, object?> row, string column, string? canonical)
    {
        if (row.TryGetValue(column, out var direct))
        {
            return XmlExportRules.ToDisplayText(direct);
        }

        if (canonical is not null)
        {
            string[] aliases = canonical switch
            {
                "name" => ["name"],
                "size" => ["size", "sizebytes"],
                "modified" => ["date", "modified", "modifiedutc", "lastmodified", "lastmodifiedutc"],
                _ => [column]
            };
            foreach (var alias in aliases)
            {
                var aliased = XmlExportRules.GetValue(row, alias);
                if (aliased is not null)
                {
                    return aliased;
                }
            }

            return null;
        }

        return XmlExportRules.GetValue(row, column);
    }

    private static string DescribeRow(Dictionary<string, object?> row, int index)
    {
        var name = XmlExportRules.GetValue(row, "name");
        return !string.IsNullOrWhiteSpace(name) ? name.Trim() : $"row {index + 1}";
    }
}
