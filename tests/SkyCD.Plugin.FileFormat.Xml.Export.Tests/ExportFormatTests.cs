using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.Testing;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SkyCD.Plugin.FileFormat.Xml.Export.Exceptions;
using SkyCD.Plugin.FileFormat.Xml.Export.Models;

using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using Xunit;

namespace SkyCD.Plugin.FileFormat.Xml.Export.Tests;

public sealed class ExportFormatTests : IDisposable
{
    private readonly DirectoryInfo workspace = Directory.CreateTempSubdirectory("skycd-xml-export-");

    public void Dispose() => workspace.Delete(recursive: true);

    [Theory]
    [InlineData(true, "skycd-xml-catalog", "Broken_X_Database")]
    [InlineData(false, "skycd-xml-list", "ItemList")]
    public async Task ExportsBothXmlShapesAndClosesOutput(bool catalog, string formatId, string rootName)
    {
        IFileExporterCapability plugin = catalog ? new XmlCatalogExportPlugin(new RecordingTranslationService()) : new XmlListExportPlugin();
        var path = Path.Combine(workspace.FullName, "export.xml");
        Assert.IsNotAssignableFrom<IFileReaderCapability>(plugin);
        Assert.Equal(formatId, plugin.SupportedFormat.FormatId);
        Assert.False(plugin.SupportedFormat.CanRead);

        var length = await plugin.WriteAsync(path, new InMemoryCatalogRepository(BuildRecords()));
        await using var target = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(target.Length, length);
        Assert.Equal(rootName, XDocument.Load(target).Root?.Name.LocalName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportsPathOnlyFromTheCatalogItem(bool catalog)
    {
        IFileExporterCapability plugin = catalog ? new XmlCatalogExportPlugin(new RecordingTranslationService()) : new XmlListExportPlugin();
        const string typedPath = "/music/song.mp3";
        CatalogItem[] records =
        [
            new("song", "song.mp3", CatalogItemKind.File)
            {
                Path = typedPath,
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["Path"] = "/wrong-path" }
            },
            new("note", "note.txt", CatalogItemKind.File)
            {
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["PaTh"] = "/property-only" }
            }
        ];
        var target = Path.Combine(workspace.FullName, "paths.xml");

        await plugin.WriteAsync(target, new InMemoryCatalogRepository(records));

        var document = XDocument.Load(target);
        var paths = catalog
            ? document.Descendants("Metadata")
                .Where(field => string.Equals((string?)field.Attribute("Name"), "path", StringComparison.OrdinalIgnoreCase))
                .Select(field => (string?)field.Attribute("Value"))
            : document.Descendants()
                .Where(field => field.Name.LocalName.Equals("path", StringComparison.OrdinalIgnoreCase))
                .Select(field => field.Value);
        Assert.Equal(typedPath, Assert.Single(paths));
    }

    [Fact]
    public async Task CatalogPreservesRootAndSiblingInputOrderWithMediaAsDisk()
    {
        CatalogItem[] records =
        [
            new("volume", "Photo Archive", CatalogItemKind.Media) { Size = 123 },
            new("z", "été.jpg", CatalogItemKind.File) { ParentId = "volume", Size = 123 },
            new("a", "ก่อน.jpg", CatalogItemKind.File) { ParentId = "volume" },
            new("root", "Other folder", CatalogItemKind.Folder)
        ];
        var target = Path.Combine(workspace.FullName, "catalog.xml");
        await new XmlCatalogExportPlugin(new RecordingTranslationService()).WriteAsync(target, new InMemoryCatalogRepository(records));

        var root = XDocument.Load(target).Root!;
        Assert.Equal(["Disk", "Folder"], root.Elements().Select(element => element.Name.LocalName));
        var disk = Assert.Single(root.Elements("Disk"));
        Assert.Equal("Photo Archive", (string?)disk.Attribute("Name"));
        Assert.Equal(["été.jpg", "ก่อน.jpg"], disk.Elements("File").Select(file => (string?)file.Attribute("Name")));
    }

    [Fact]
    public async Task BothXmlFormatsPreserveEntryMetadataAndModificationTime()
    {
        const string dimensions = "4000 × 3000";
        const string timestamp = "2024-07-14T09:30:45Z";
        var records = BuildRecords();
        records[1] = records[1] with
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["Dimensions"] = dimensions, [KnownPropertyKeys.LastWriteTime] = timestamp }
        };
        var list = Path.Combine(workspace.FullName, "list.xml");
        var catalog = Path.Combine(workspace.FullName, "catalog.xml");
        await new XmlListExportPlugin().WriteAsync(list, new InMemoryCatalogRepository(records));
        await new XmlCatalogExportPlugin(new RecordingTranslationService()).WriteAsync(catalog, new InMemoryCatalogRepository(records));

        var listXml = XDocument.Load(list);
        var catalogXml = XDocument.Load(catalog);
        Assert.Equal(dimensions, Assert.Single(listXml.Descendants("Dimensions")).Value);
        Assert.Empty(listXml.Descendants("properties"));
        var metadata = Assert.Single(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "Dimensions");
        Assert.Equal(dimensions, (string?)metadata.Attribute("Value"));
        Assert.DoesNotContain(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "properties");
        Assert.Equal(timestamp, Assert.Single(listXml.Descendants("Modified")).Value);
        Assert.Equal(timestamp, (string?)Assert.Single(catalogXml.Descendants("File")).Attribute("Date"));
    }

    [Fact]
    public async Task ListKeepsInputOrderAndWritesOneSizePerItem()
    {
        var target = Path.Combine(workspace.FullName, "list.xml");
        var records = BuildRecords();
        await new XmlListExportPlugin().WriteAsync(target, new InMemoryCatalogRepository(records.Reverse()));

        var items = XDocument.Load(target).Descendants("Item").ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Single(item.Elements("Size")));
        Assert.Equal("Track.mp3", (string?)items[0].Element("Name"));
        Assert.Equal("12345", (string?)items[0].Element("Size"));
        Assert.Equal("Root Folder", (string?)items[1].Element("Name"));
    }

    [Fact]
    public async Task ListOptionsPreserveColumnOrderLabelsDatabaseNameAndStylesheet()
    {
        var target = Path.Combine(workspace.FullName, "selected.xml");
        var record = new CatalogItem("track", "Track", CatalogItemKind.File)
        {
            Size = 30,
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["Display label"] = "Example" }
        };

        await new XmlListExportPlugin().WriteAsync(target, new InMemoryCatalogRepository(new CatalogItem[] { record }), new XmlExportOptions
        {
            DatabaseName = "My selection",
            Stylesheet = "layout.xsl",
            Columns = ["Display label", "SizeBytes", "Name"]
        });

        var document = XDocument.Load(target);
        var stylesheet = Assert.Single(document.Nodes().OfType<XProcessingInstruction>());
        Assert.Equal("xml-stylesheet", stylesheet.Target);
        Assert.Equal("type=\"text/xsl\" href=\"layout.xsl\"", stylesheet.Data);
        Assert.Equal("My selection", (string?)document.Root!.Attribute("Database"));
        var item = Assert.Single(document.Root.Elements("Item"));
        Assert.Equal(["Display_label", "Size", "Name"], item.Elements().Select(element => element.Name.LocalName));
        Assert.Equal("Display label", (string?)item.Element("Display_label")?.Attribute("Label"));
        Assert.Equal("Example", (string?)item.Element("Display_label"));
    }

    [Fact]
    public async Task RejectsInvalidStylesheetsAndCircularParentsBeforeOpeningOutput()
    {
        var target = Path.Combine(workspace.FullName, "invalid.xml");
        await Assert.ThrowsAsync<XmlExportInvalidValueException>(() => new XmlListExportPlugin().WriteAsync(
            target, new InMemoryCatalogRepository(), new XmlExportOptions { Stylesheet = "../unsafe.xsl" }));
        CatalogItem[] records =
        [
            new("a", "A", CatalogItemKind.Folder) { ParentId = "b" },
            new("b", "B", CatalogItemKind.Folder) { ParentId = "a" }
        ];
        var cycle = await Assert.ThrowsAnyAsync<XmlExportException>(() =>
            new XmlCatalogExportPlugin(new RecordingTranslationService()).WriteAsync(target, new InMemoryCatalogRepository(records)));
        Assert.Contains("Circular parent relationship", cycle.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task CancellationAndExistingFilesDoNotOverwriteDestinations()
    {
        var target = Path.Combine(workspace.FullName, "existing.xml");
        var plugin = new XmlListExportPlugin();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plugin.WriteAsync(target, new InMemoryCatalogRepository(), cancellationToken: cancellation.Token));
        Assert.False(File.Exists(target));

        await File.WriteAllTextAsync(target, "previous export");
        await Assert.ThrowsAsync<IOException>(() => plugin.WriteAsync(target, new InMemoryCatalogRepository()));
        Assert.Equal("previous export", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task BothFormatsRetainTheirOwnDataLossRules()
    {
        var row = new CatalogItem("a", "A", CatalogItemKind.File)
        {
            ParentId = "root",
            Size = 2,
            Status = "tracked",
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["Note"] = "test" }
        };
        var list = new XmlListExportPlugin();
        IFileWriterCapability catalog = new XmlCatalogExportPlugin(new RecordingTranslationService());

        Assert.Equal(1, (await list.AssessDataLossAsync("list.xml", new InMemoryCatalogRepository(new[] { row })))[FileFormatDataLossCategories.EntryIds]);
        Assert.False((await catalog.AssessDataLossAsync("catalog.xml", new InMemoryCatalogRepository(new[] { row }))).HasLoss);
    }

    private static CatalogItem[] BuildRecords() =>
    [
        new("root-1", "Root Folder", CatalogItemKind.Folder) { ChildrenCount = 1, Path = @"C:\Music" },
        new("file-1", "Track.mp3", CatalogItemKind.File)
        {
            ParentId = "root-1",
            Size = 12345,
            Path = @"C:\Music\Track.mp3"
        }
    ];
}
