using System.Reflection;
using Freenet.L10n;

namespace Freenet.Pluginmanager;

/// <summary>
/// Interface that plugins with their own l10n files must implement. Converted from
/// freenet.pluginmanager.FredPluginBaseL10n (Java ClassLoader → the plugin's Assembly).
/// </summary>
public interface IFredPluginBaseL10n
{
    /// <summary>Called when the user changes the language.</summary>
    void SetLanguage(BaseL10n.LANGUAGE newLanguage);

    /// <summary>The base path of the l10n resources, e.g. "plugins/myplugin/l10n/".</summary>
    string GetL10nFilesBasePath();

    /// <summary>The l10n file mask, containing "${lang}".</summary>
    string GetL10nFilesMask();

    /// <summary>The override file mask, containing "${lang}".</summary>
    string GetL10nOverrideFilesMask();

    /// <summary>The assembly containing the plugin's resources (Java: getPluginClassLoader()).</summary>
    Assembly GetPluginClassLoader();
}
