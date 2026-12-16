[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/plugin-tests.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/actions/workflows/plugin-tests.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# XML Catalog Export

SkyCD keeps a catalog of your disks, folders, and files. This plugin adds two export
formats that write the catalog into a plain XML file, a text format that spreadsheets,
scripts, and other catalog programs can read. One format keeps the folder structure so
every entry sits inside its parent disk and folder; the other writes a flat list where
each entry is a single record. You get a portable copy of your collection that other
tools can import or analyze. Requires SkyCD 3.0.3 or later.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "XML Catalog Export" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.FileFormat.Xml.Export.*.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/releases).
   A `.nupkg` file is a ZIP archive.
2. Extract it and copy the plugin files into a new folder under your SkyCD plugin
   folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Usage

1. Open the catalog you want to export in SkyCD.
2. Choose **File → Export...** in the main menu.
3. In the "Export catalog" dialog, pick one of the two formats this plugin adds:
   - **SkyCD XML Catalog Export**: keeps the hierarchy, with disks, folders, and files
     nested inside each other.
   - **SkyCD XML List Export**: writes a flat list where each entry is one item, with no
     nesting.
4. Choose a destination folder and file name. SkyCD writes every entry in the open
   catalog to that `.xml` file and confirms with "Exported catalog to ..." in the status
   bar. The format you picked becomes the default for your next export.

Both formats write UTF-8 XML 1.0 files. If an entry is missing a name, or a value
contains a character that XML cannot represent, the export stops and names the entry and
the field so you can correct it.

### Hierarchical export (`SkyCD XML Catalog Export`)

The file starts with a `<Broken_X_Database>` element whose `Name` attribute carries the
catalog name (defaults to the file name). Disks become `<Disk>` elements, folders become
`<Folder>`, and files become `<File>`. Each element has `Name`, `Size` (byte count), and
`Date` (last modified, in UTC; omitted when unknown) attributes. Any other field you keep
on an entry is written as a `<Metadata Name="..." Value="..." />` child element.

```xml
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Broken_X_Database Name="My Movies">
  <Disk Name="External SSD" Size="4001078640" Date="2026-11-13T10:15:30Z">
    <Folder Name="2026 Rips" Size="123" Date="2026-11-13T10:15:30Z">
      <File Name="movie.mkv" Size="123" Date="2026-11-13T10:15:30Z">
        <Metadata Name="status" Value="Owned" />
      </File>
    </Folder>
  </Disk>
</Broken_X_Database>
```

### Flat list export (`SkyCD XML List Export`)

The file starts with an `<ItemList>` element whose `Database` attribute carries the
catalog name. Each entry becomes an `<Item>` with a `Type` attribute (`Disk`, `Folder`,
or `File`). Fields become child elements: `<Name>`, `<Size>`, `<Modified>`, and one
element per other field, named after the field.

```xml
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<ItemList Database="My Movies">
  <Item Type="Disk">
    <Name>External SSD</Name>
    <Size>4001078640</Size>
    <Modified>2026-11-13T10:15:30Z</Modified>
  </Item>
  <Item Type="File">
    <Name>movie.mkv</Name>
    <Size>123</Size>
  </Item>
</ItemList>
```

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Xml.Export/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK. The plugin builds against the published
  `SkyCD.SDK` package, so restore requires access to the SkyCD GitHub Packages feed.
- Build and test (the repository has no solution file; build each project):
  `dotnet build src/SkyCD.Plugin.FileFormat.Xml.Export/SkyCD.Plugin.FileFormat.Xml.Export.csproj -c Release`
  and `dotnet test tests/SkyCD.Plugin.FileFormat.Xml.Export.Tests/SkyCD.Plugin.FileFormat.Xml.Export.Tests.csproj -c Release --no-build`.

## License

[MIT](LICENSE).