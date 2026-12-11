using System.Linq;
using SkyCD.Plugin.FileFormat.Xml.Export.Exceptions;
using SkyCD.SDK.Localization;
using Xunit;

namespace SkyCD.Plugin.FileFormat.Xml.Export.Tests;

public sealed class ExceptionCatalogTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("lt")]
    public void ExporterRegistersTranslationsForTypedExportErrors(string culture)
    {
        var registry = new RecordingRegistry();
        _ = new XmlCatalogExportPlugin(registry);

        var catalog = Assert.IsType<EmbeddedTranslationCatalog>(registry.Catalog);
        var yaml = Assert.IsType<string>(catalog.GetCatalog(culture));
        var baseType = typeof(XmlExportException);
        var exceptionTypes = baseType.Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(baseType)).ToArray();
        Assert.NotEmpty(exceptionTypes);
        Assert.All(exceptionTypes, exceptionType =>
        {
            var key = ExceptionTranslationKey.FromType(exceptionType);
            Assert.Contains($"              {key[(key.LastIndexOf('.') + 1)..]}: \"", yaml);
        });
    }

    private sealed class RecordingRegistry : ITranslationRegistry
    {
        public EmbeddedTranslationCatalog? Catalog { get; private set; }

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => Catalog = catalog;
    }
}
