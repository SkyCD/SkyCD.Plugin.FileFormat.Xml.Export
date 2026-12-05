using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.FileFormat.Xml.Export.Tests;

public sealed class ExportFormatTests
{
    [Theory]
    [InlineData("skycd-xml-catalog", "Broken_X_Database")]
    [InlineData("skycd-xml-list", "ItemList")]
    public async Task ExportingXmlUsesTheFormatSelectedInThePicker(string formatId, string rootName)
    {
        var service = new FormatExportTestWriter(new FileFormatManager(
            [new XmlCatalogExportPlugin(), new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");

        await service.ExportAsync(target, formatId, BuildDocuments(), []);

        Assert.Equal(rootName, XDocument.Load(target).Root?.Name.LocalName);
    }

    [Fact]
    public async Task ExportCatalogXml_WritesMediaAsDiskWithItsChildren()
    {
        var service = new FormatExportTestWriter(new FileFormatManager([new XmlCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.xml");
        CatalogDocument[] documents =
        [
            new() { Id = "volume", Name = "Photo Archive", Type = CatalogDocumentType.Media, Size = 123 },
            new() { Id = "photo", ParentId = "volume", Name = "été.jpg", Type = CatalogDocumentType.File, Size = 123 }
        ];

        await service.ExportAsync(target, "skycd-xml-catalog", documents, []);

        var root = XDocument.Load(target).Root!;
        Assert.Equal("Broken_X_Database", root.Name.LocalName);
        var disk = Assert.Single(root.Elements("Disk"));
        Assert.Equal("Photo Archive", (string?)disk.Attribute("Name"));
        Assert.Equal("été.jpg", (string?)Assert.Single(disk.Elements("File")).Attribute("Name"));
    }

    [Fact]
    public async Task DesktopXmlExportsIncludeEntryProperties()
    {
        const string dimensions = "4000 × 3000";
        var service = new FormatExportTestWriter(new FileFormatManager(
            [new XmlListExportPlugin(), new XmlCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var documents = BuildDocuments();
        documents[1].Properties["Dimensions"] = dimensions;

        var list = workspace.GetPath("list.xml");
        var catalog = workspace.GetPath("catalog.xml");
        await service.ExportAsync(list, "skycd-xml-list", documents, []);
        await service.ExportAsync(catalog, "skycd-xml-catalog", documents, []);

        var listXml = XDocument.Load(list);
        var catalogXml = XDocument.Load(catalog);
        Assert.Equal(dimensions, Assert.Single(listXml.Descendants("Dimensions")).Value);
        Assert.Empty(listXml.Descendants("properties"));
        var metadata = Assert.Single(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "Dimensions");
        Assert.Equal(dimensions, (string?)metadata.Attribute("Value"));
        Assert.DoesNotContain(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "properties");
    }

    [Fact]
    public async Task DesktopXmlListExportWritesOneSizePerItem()
    {
        var service = new FormatExportTestWriter(new FileFormatManager([new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("list.xml");

        await service.ExportAsync(target, "skycd-xml-list", BuildDocuments(), []);

        var items = XDocument.Load(target).Descendants("Item").ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Single(item.Elements("Size")));
        var file = Assert.Single(items, item => (string?)item.Element("Name") == "Track.mp3");
        Assert.Equal("12345", (string?)file.Element("Size"));
    }

    [Fact]
    public async Task WritesProvidedModificationTimeToBothXmlFormats()
    {
        const string timestamp = "2024-07-14T09:30:45Z";
        using var workspace = new TestWorkspace();
        var documents = BuildDocuments();
        documents[1].Properties["LastWriteTime"] = timestamp;
        var writer = new FormatExportTestWriter(new FileFormatManager([new XmlListExportPlugin(), new XmlCatalogExportPlugin()]));
        var list = workspace.GetPath("list.xml");
        var catalog = workspace.GetPath("catalog.xml");
        await writer.ExportAsync(list, "skycd-xml-list", documents, []);
        await writer.ExportAsync(catalog, "skycd-xml-catalog", documents, []);

        Assert.Equal(timestamp, Assert.Single(XDocument.Load(list).Descendants("Modified")).Value);
        Assert.Equal(timestamp, (string?)Assert.Single(XDocument.Load(catalog).Descendants("File")).Attribute("Date"));
    }

    private static List<CatalogDocument> BuildDocuments() =>
    [
        new()
        {
            Id = "root-1",
            Name = "Root Folder",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music" }
        },
        new()
        {
            Id = "file-1",
            ParentId = "root-1",
            Name = "Track.mp3",
            Type = CatalogDocumentType.File,
            Size = 12345,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music\Track.mp3" }
        }
    ];

    private sealed class FormatExportTestWriter(FileFormatManager formats)
    {
        public Task ExportAsync(string path, string? formatId, IReadOnlyList<CatalogDocument> documents,
            IReadOnlyList<FileFormatDataLossItem> scope)
        {
            var rows = CatalogSaveSnapshot.BuildRows(documents);
            for (var index = 0; index < documents.Count; index++)
            {
                if (documents[index].Properties.TryGetValue("LastWriteTime", out var value))
                {
                    rows[index]["modified"] = value;
                }
            }

            return formats.WriteFileAsync(formatId ?? "skycd-xml-list", path, rows, overwrite: true,
                catalogScopeItems: scope);
        }
    }
}
