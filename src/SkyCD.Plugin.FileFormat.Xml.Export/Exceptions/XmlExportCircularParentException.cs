namespace SkyCD.Plugin.FileFormat.Xml.Export.Exceptions;

internal sealed class XmlExportCircularParentException(string affectedEntries)
    : XmlExportException($"Circular parent relationship affects {affectedEntries}.")
{
}
