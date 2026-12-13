using Freenet.Config;
using Freenet.L10n;

namespace Freenet.Pluginmanager;

/// <summary>A plugin providing its own translations.</summary>
public interface IFredPluginL10n
{
    string GetString(string key);

    void SetLanguage(BaseL10n.LANGUAGE newLanguage);
}

/// <summary>A plugin with its own configuration options.</summary>
public interface IFredPluginConfigurable : IFredPluginL10n
{
    /// <summary>Registers the plugin's options; called before runPlugin, on the caller's thread.</summary>
    void SetupConfig(SubConfig subconfig);
}
