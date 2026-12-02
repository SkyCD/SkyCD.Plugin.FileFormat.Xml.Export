# XML Catalog Export for SkyCD

Exports SkyCD catalog data using the XML Catalog Export plugin.

## Install and use

In SkyCD 3, open **Options → Plugins → Browse**, search for **XML Catalog Export**, and install the plugin. Restart SkyCD to load it.

## Build

Use the .NET 10 SDK and read access to SkyCD GitHub Packages.

    dotnet build src/SkyCD.Plugin.FileFormat.Xml.Export/SkyCD.Plugin.FileFormat.Xml.Export.csproj -c Release

## License

[MIT](LICENSE).
