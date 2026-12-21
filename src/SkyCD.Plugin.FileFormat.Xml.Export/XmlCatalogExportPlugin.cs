using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Plugin.FileFormat.Xml.Export.Exceptions;
using SkyCD.Plugin.FileFormat.Xml.Export.Export;
using SkyCD.Plugin.FileFormat.Xml.Export.Models;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Writing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Xml;
using System;

namespace SkyCD.Plugin.FileFormat.Xml.Export;

/// <summary>
/// Export-only hierarchical XML catalog writer (format id <c>skycd-xml-catalog</c>).
/// Writes the selected catalog items as a nested <c>Broken_X_Database</c> document
/// with <c>Disk</c>, <c>Folder</c>, and <c>File</c> elements carrying <c>Name</c>,
/// unsigned-decimal <c>Size</c>, and ISO-8601 <c>Date</c> attributes. Additional
/// typed metadata travels as child <c>Metadata Name="..." Value="..." /</c>
/// elements. Rows stream through an <see cref="XmlWriter"/> so large catalogs are
/// never held as an XML document in memory.
/// </summary>
public sealed class XmlCatalogExportPlugin : IFileExporterCapability
{

    public XmlCatalogExportPlugin(ITranslationService registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.RegisterCatalog(new EmbeddedTranslationCatalog(typeof(XmlCatalogExportPlugin).Assembly,
            "SkyCD.Plugin.FileFormat.Xml.Export.Translations."));
    }

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-xml-catalog",
            DisplayName: "SkyCD XML Catalog Export",
            Extensions: [".xml"],
            MimeTypes: ["application/xml", "text/xml"],
            CanRead: false,
            CanWrite: true);

    public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName, ICatalog catalog,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var loss = new FileFormatDataLossCollection();
        loss.Add(FileFormatDataLossCategories.CatalogMetadata, catalog.Properties.Count);
        return Task.FromResult(loss);
    }

    public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
        CancellationToken cancellationToken = default) =>
        WriteAsync(destinationPath, catalog, new XmlExportOptions(), cancellationToken);

    /// <summary>Writes the hierarchical XML document using the selected settings.</summary>
    public async Task<long> WriteAsync(string destinationPath, ICatalog catalog,
        XmlExportOptions export,
        CancellationToken cancellationToken = default)
    {
        var records = catalog.Items.GetAll(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var databaseName = XmlExportRules.ResolveDatabaseName(export.DatabaseName, Path.GetFileName(destinationPath), "(database)");
        var stylesheet = XmlExportRules.ValidateStylesheet("(database)", export.Stylesheet);
        var nodes = await BuildNodesAsync(records, cancellationToken);
        var roots = LinkHierarchy(nodes, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        long bytesWritten;
        await using (var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write,
                         FileShare.None, bufferSize: 4096, useAsync: true))
        {
            await using var writer = XmlExportRules.CreateWriter(output);
            await XmlExportRules.WriteHeaderAsync(writer, stylesheet);
            await writer.WriteStartElementAsync(null, "Broken_X_Database", null);
            await writer.WriteAttributeStringAsync(null, "Name", null, databaseName);
            await WriteNodesAsync(writer, roots, cancellationToken);
            await writer.WriteEndElementAsync();
            await writer.FlushAsync();
            await output.FlushAsync(cancellationToken);
            bytesWritten = output.Length;
        }

        return bytesWritten;
    }

    private static async Task WriteNodesAsync(XmlWriter writer, IReadOnlyList<CatalogNode> roots,
        CancellationToken cancellationToken)
    {
        var stack = new Stack<(CatalogNode Node, bool ChildrenWritten)>();
        foreach (var root in roots)
        {
            stack.Push((root, false));
            while (stack.TryPop(out var entry))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (node, childrenWritten) = entry;
                if (!childrenWritten)
                {
                    await WriteNodeStartAsync(writer, node);
                    if (node.Children.Count > 0)
                    {
                        stack.Push((node, true));
                        for (var index = node.Children.Count - 1; index >= 0; index--)
                        {
                            stack.Push((node.Children[index], false));
                        }

                        continue;
                    }
                }

                await writer.WriteEndElementAsync();
            }
        }
    }

    private static async Task<List<CatalogNode>> BuildNodesAsync(IAsyncEnumerable<CatalogItem> records,
        CancellationToken cancellationToken)
    {
        var nodes = new List<CatalogNode>();
        await foreach (var record in records.WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = XmlExportRules.ProjectRecord(record);
            var identity = DescribeRow(row, nodes.Count);
            var name = XmlExportRules.GetValue(row, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new XmlExportInvalidValueException(identity, "Name", "Every exported item must have a name.");
            }

            var dateValue = row.GetValueOrDefault("modified");
            var node = new CatalogNode
            {
                Identity = identity,
                NodeId = record.Id,
                ParentId = record.ParentId,
                ElementName = XmlExportRules.MapKindElement(XmlExportRules.GetValue(row, "kind")),
                Name = name,
                Size = XmlExportRules.FormatSize(identity, "Size", XmlExportRules.GetValue(row, "size")),
                Date = XmlExportRules.FormatTimestamp(identity, "Date", dateValue)
            };

            XmlExportRules.ValidateText(identity, "Name", name);
            foreach (var (key, value) in XmlExportRules.ExpandProperties(row))
            {
                if (XmlExportRules.IsStructuralCatalogKey(key) || value is null)
                {
                    continue;
                }

                var text = XmlExportRules.ToDisplayText(value) ?? string.Empty;
                XmlExportRules.ValidateText(identity, key, key);
                XmlExportRules.ValidateText(identity, key, text);
                node.Metadata.Add((key, text));
            }

            nodes.Add(node);
        }

        return nodes;
    }

    private static List<CatalogNode> LinkHierarchy(List<CatalogNode> nodes, CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, CatalogNode>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (!string.IsNullOrEmpty(node.NodeId) && !byId.ContainsKey(node.NodeId))
            {
                byId[node.NodeId] = node;
            }
        }

        var roots = new List<CatalogNode>(nodes.Count);
        foreach (var node in nodes)
        {
            if (!string.IsNullOrEmpty(node.ParentId)
                && byId.TryGetValue(node.ParentId, out var parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        // Each node has at most one parent, so cycles and their descendants cannot be reached from a root.
        var reachable = new HashSet<CatalogNode>();
        var pending = new Stack<CatalogNode>(roots);
        while (pending.TryPop(out var node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            reachable.Add(node);
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        if (reachable.Count != nodes.Count)
        {
            var affected = nodes.Where(node => !reachable.Contains(node))
                .Select(node => $"'{node.Identity}' (ID '{node.NodeId}')");
            throw new XmlExportCircularParentException(string.Join(", ", affected));
        }

        return roots;
    }

    private static async Task WriteNodeStartAsync(XmlWriter writer, CatalogNode node)
    {
        await writer.WriteStartElementAsync(null, node.ElementName, null);
        await writer.WriteAttributeStringAsync(null, "Name", null, node.Name);
        await writer.WriteAttributeStringAsync(null, "Size", null,
            node.Size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (node.Date is not null)
        {
            await writer.WriteAttributeStringAsync(null, "Date", null, node.Date);
        }

        foreach (var (name, value) in node.Metadata)
        {
            await writer.WriteStartElementAsync(null, "Metadata", null);
            await writer.WriteAttributeStringAsync(null, "Name", null, name);
            await writer.WriteAttributeStringAsync(null, "Value", null, value);
            await writer.WriteEndElementAsync();
        }
    }

    private static string DescribeRow(Dictionary<string, object?> row, int index)
    {
        var name = XmlExportRules.GetValue(row, "name");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        var nodeId = XmlExportRules.GetValue(row, "nodeid");
        return !string.IsNullOrWhiteSpace(nodeId) ? $"node {nodeId.Trim()}" : $"row {index + 1}";
    }

    private sealed class CatalogNode
    {
        public required string Identity { get; init; }

        public string? NodeId { get; init; }

        public string? ParentId { get; init; }

        public required string ElementName { get; init; }

        public required string Name { get; init; }

        public ulong Size { get; init; }

        public string? Date { get; init; }

        public List<(string Name, string Value)> Metadata { get; } = [];

        public List<CatalogNode> Children { get; } = [];
    }
}
