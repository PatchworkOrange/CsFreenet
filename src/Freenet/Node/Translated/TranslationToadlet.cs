using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using KeyIterator = Freenet.Support.SimpleFieldSet.KeyIteratorImpl;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A toadlet dedicated to translations ... and easing the work of translators
 * 
 * @author Florent Daigni&egrave;re &lt;nextgens@freenetproject.org&gt;
 * @author Artefact2
 */
public partial class TranslationToadlet : Toadlet {
	public const string TOADLET_URL = "/translation/";
	private readonly NodeClientCore core;
	private BaseL10n @base;
	private string translatingFor;

	internal TranslationToadlet(IHighLevelSimpleClient client, NodeClientCore core) : base(client) {
		this.core = core;
		this.@base = NodeL10n.GetBase();
		this.translatingFor = "Node";
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;
		
		bool showEverything = !request.IsParameterSet("toTranslateOnly");
		
		
		if (request.IsParameterSet("getOverrideTranlationFile")) {
			SimpleFieldSet sfs = this.@base.GetOverrideForCurrentLanguageTranslation();
			if(sfs == null) {
				base.SendErrorPage(ctx, 503 /* Service Unavailable */, "Service Unavailable", L10n("noCustomTranslations"));
				return;
			}
			byte[] data = sfs.ToOrderedString().JGetBytesUtf8();
			MultiValueTable<string, string> head = MultiValueTable.From(
				"Content-Disposition",
				"attachment; filename=\"" + this.@base.GetL10nOverrideFileName(this.@base.GetSelectedLanguage()) + '"'
			);
			ctx.SendReplyHeaders(200, "Found", head, "text/plain; charset=utf-8", data.Length);
			ctx.WriteData(data);
			return;
		} else if (request.IsParameterSet("translation_updated")) {
			string key = request.GetParam("translation_updated");
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("translationUpdatedTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode translationNode = contentNode.AddChild("div", "class", "translation");
			HTMLNode legendTable = translationNode.AddChild("table", "class", "translation");
			
			HTMLNode legendRow = legendTable.AddChild("tr").AddChild("b");
			legendRow.AddChild("td", "class", "translation-key", L10n("translationKeyLabel"));
			legendRow.AddChild("td", "class", "translation-key", L10n("originalVersionLabel"));
			legendRow.AddChild("td", "class", "translation-key", L10n("currentTranslationLabel"));
			
			HTMLNode contentRow = legendTable.AddChild("tr");
			contentRow.AddChild("td", "class", "translation-key",
					key
			);
			contentRow.AddChild("td", "class", "translation-orig",
					this.@base.GetDefaultString(key)
			);
			contentRow.AddChild("td", "class", "translation-new",
					this.@base.GetString(key)
			);
			
			HTMLNode footer = translationNode.AddChild("div", "class", "warning");
			footer.AddChild("a", "href", TOADLET_URL+"?getOverrideTranlationFile").AddChild("#", L10n("downloadTranslationsFile"));
			footer.AddChild("%", "&nbsp;&nbsp;");
			footer.AddChild("a", "href", TOADLET_URL+"?translate="+key+ (showEverything ? "" : "&toTranslateOnly")).AddChild("#", L10n("reEdit"));
			footer.AddChild("%", "&nbsp;&nbsp;");
			footer.AddChild("a", "href", TOADLET_URL + (showEverything ? "" : "?toTranslateOnly")).AddChild("#", L10n("returnToTranslations"));

			this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;				
		} else if (request.IsParameterSet("translate")) {
			bool gotoNext = request.IsParameterSet("gotoNext");
			string key = request.GetParam("translate");
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("translationUpdateTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode translationNode = contentNode.AddChild("div", "class", "translation");
			HTMLNode updateForm =  ctx.AddFormChild(translationNode, TOADLET_URL, "trans_update");
			HTMLNode legendTable = updateForm.AddChild("table", "class", "translation");
			
			HTMLNode legendRow = legendTable.AddChild("tr");
			legendRow.AddChild("td", "class", "translation-key", L10n("translationKeyLabel"));
			legendRow.AddChild("td", "class", "translation-key", L10n("originalVersionLabel"));
			legendRow.AddChild("td", "class", "translation-key", L10n("currentTranslationLabel"));
			
			HTMLNode contentRow = legendTable.AddChild("tr");
			contentRow.AddChild("td", "class", "translation-key",
					key
			);
			contentRow.AddChild("td", "class", "translation-orig",
					this.@base.GetDefaultString(key)
			);
			
			contentRow.AddChild("td", "class", "translation-new").AddChild(
					"textarea",
					new string[] { "name", "rows", "cols" },
					new string[] { "trans", "20", "80" },
					this.@base.GetString(key));
			
			contentRow.AddChild("input", 
					new string[] { "type", "name", "value" }, 
					new string[] { "hidden", "key", key
			});

			updateForm.AddChild("input", 
					new string[] { "type", "name", "value" }, 
					new string[] { "submit", "translation_update", L10n("updateTranslationCommand")
			});
			updateForm.AddChild("input", new string[] { "type", "name" , (gotoNext ? "checked" : "unchecked") } , new string[] { "checkbox", "gotoNext", ""}, L10n("gotoNext"));
			if(!showEverything)
				updateForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "toTranslateOnly", key });
			
			updateForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel") });
			this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		} else if (request.IsParameterSet("remove")) {
			string key = request.GetParam("remove");
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("removeOverrideTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-warning", L10n("removeOverrideWarningTitle"), contentNode, "translation-override", true);
			content.AddChild("p").AddChild("#",
					NodeL10n.GetBase().GetString("TranslationToadlet.confirmRemoveOverride", new string[] { "key", "value" },
							new string[] { key, this.@base.GetString(key) }));
			HTMLNode removeForm = ctx.AddFormChild(content.AddChild("p"), TOADLET_URL, "remove_confirmed");
			if(!showEverything)
				removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "toTranslateOnly", key });
			removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "remove_confirm", key });
			removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove_confirmed", L10n("remove") });
			removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel") });
			
			this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		}

		PageNode page_1 = ctx.GetPageMaker().GetPageNode(L10n("translationUpdateTitle"), ctx);
		HTMLNode contentNode_1 = page_1.GetContentNode();

		HTMLNode translatingForBox = ctx.GetPageMaker().GetInfobox(null, L10n("selectTranslation"), contentNode_1);
		List<string> elementsToTranslate = new List<string>();
		elementsToTranslate.JAdd("Node");
		foreach (PluginInfoWrapper pluginInfo in this.core.GetNode().GetPluginManager().GetPlugins()) {
			if(!pluginInfo.IsBaseL10nPlugin()) {
				continue;
			}

			elementsToTranslate.JAdd(pluginInfo.GetPluginClassName());
		}

		HTMLNode translatingForForm = ctx.AddFormChild(translatingForBox, TOADLET_URL, "ChooseWhatToTranslate").AddChild("p", L10n("showTranslationOf"));
		HTMLNode translatingForOption = translatingForForm.AddChild("select", "name", "translating_for");
		foreach (string element in elementsToTranslate) {
			HTMLNode option =	translatingForOption.AddChild("option", "name", element, element);
			if(element.JEquals(this.translatingFor)) {
				option.AddAttribute("selected", "selected");
			}
		}
		translatingForForm.AddChild("input", "type", "submit");

		HTMLNode translationNode_1 = contentNode_1.AddChild("div", "class", "translation");
		HTMLNode translationHeaderNode = translationNode_1.AddChild("p");
		translationHeaderNode.AddChild("#", L10n("contributingToLabelWithLang", "lang", this.@base.GetSelectedLanguage().fullName));
		translationHeaderNode.AddChild("a", "href", TOADLET_URL+"?getOverrideTranlationFile").AddChild("#", L10n("downloadTranslationsFile"));
		translationHeaderNode.AddChild("#", " ");
		if(showEverything)
			translationHeaderNode.AddChild("a", "href", TOADLET_URL+"?toTranslateOnly").AddChild("#", L10n("hideAlreadyTranslated"));
		else
			translationHeaderNode.AddChild("a", "href", TOADLET_URL).AddChild("#", L10n("showEverything"));
		HTMLNode legendTable_1 = translationNode_1.AddChild("table", "class", "translation");
		
		HTMLNode legendRow_1 = legendTable_1.AddChild("tr");
		legendRow_1.AddChild("td", "class", "translation-key", L10n("translationKeyLabel"));
		legendRow_1.AddChild("td", "class", "translation-key", L10n("originalVersionLabel"));
		legendRow_1.AddChild("td", "class", "translation-key", L10n("currentTranslationLabel"));
		
		KeyIterator it = this.@base.GetDefaultLanguageTranslation().KeyIterator("");
		
		while(it.HasNext()) {
			string key = it.NextKey();
			bool isOverriden = this.@base.IsOverridden(key);
			if(!showEverything && (isOverriden || (this.@base.GetString(key, true) != null))) continue;
			HTMLNode contentRow = legendTable_1.AddChild("tr");
			contentRow.AddChild("td", "class", "translation-key",
					key
			);
			contentRow.AddChild("td", "class", "translation-orig",
					this.@base.GetDefaultString(key)
			);
			
			contentRow.AddChild("td", "class", "translation-new").AddChild(_setOrRemoveOverride(key, isOverriden, showEverything));
		}
		
		this.WriteHTMLReply(ctx, 200, "OK", page_1.Generate());
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;
		
		if(request.IsPartSet("translating_for")) {
			string translateFor = request.GetPartAsStringFailsafe("translating_for", 255);

			foreach (PluginInfoWrapper pluginInfo in this.core.GetNode().GetPluginManager().GetPlugins()) {
				if(translateFor.JEquals(pluginInfo.GetPluginClassName()) && pluginInfo.IsBaseL10nPlugin()) {
					IFredPluginBaseL10n plugin = (IFredPluginBaseL10n) pluginInfo.GetPlugin();
					this.translatingFor = translateFor;
					this.@base = new PluginL10n(plugin).GetBase();
				}
			}

			if(translateFor.JEquals("Node")) {
				this.translatingFor = "Node";
				this.@base = NodeL10n.GetBase();
			}

			RedirectTo(ctx, TOADLET_URL);
			return;
		}
		
		bool toTranslateOnly = request.IsPartSet("toTranslateOnly");
		
		if(!request.GetPartAsStringFailsafe("translation_update", 32).JIsEmpty()){
			string key = request.GetPartAsStringFailsafe("key", 256);
			this.@base.SetOverride(key, Encoding.UTF8.GetString(BucketTools.ToByteArray(request.GetPart("trans"))).JTrim());
			
			if("on".JEqualsIgnoreCase(request.GetPartAsStringFailsafe("gotoNext", 7))) {
				KeyIterator it = @base.GetDefaultLanguageTranslation().KeyIterator("");
				
				while(it.HasNext()) {
					string newKey = it.NextKey();
					bool isOverriden = this.@base.IsOverridden(newKey);
					if(isOverriden || (this.@base.GetString(newKey, true) != null))
						continue;
					RedirectTo(ctx, TOADLET_URL+"?gotoNext&translate="+newKey+ (toTranslateOnly ? "&toTranslateOnly" : ""));
					return;
				}
			}
			
			RedirectTo(ctx, TOADLET_URL+"?translation_updated="+key+ (toTranslateOnly ? "&toTranslateOnly" : ""));
			return;
		} else if(!request.GetPartAsStringFailsafe("remove_confirmed", 32).JIsEmpty()) {
			string key = request.GetPartAsStringFailsafe("remove_confirm", 256).JTrim();
			this.@base.SetOverride(key, "");
			
			RedirectTo(ctx, TOADLET_URL+"?translation_updated="+key+ (toTranslateOnly ? "&toTranslateOnly" : ""));
			return;
		}else // Shouldn't reach that point!
			RedirectTo(ctx, "/");
	}
	
	private void RedirectTo(IToadletContext ctx, string target) {
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", target);
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}

	private HTMLNode _setOrRemoveOverride(string key, bool isOverriden, bool showEverything) {
		string value = this.@base.GetString(key, true);
		
		HTMLNode translationField = new HTMLNode("span", "class", isOverriden ? "translate_d" : "translate_it");
		if(value == null) {
			translationField.AddChild("#", this.@base.GetDefaultString(key));
			translationField.AddChild("a", "href", TranslationToadlet.TOADLET_URL+"?translate=" + key + (showEverything ? "" : "&toTranslateOnly")).AddChild("small", L10n("bracketTranslateIt"));
		} else {
			translationField.AddChild("#", this.@base.GetString(key));
			translationField.AddChild("a", "href", TranslationToadlet.TOADLET_URL+"?translate=" + key + (showEverything ? "" : "&toTranslateOnly")).AddChild("small", L10n("bracketUpdateTranslation"));
			if(isOverriden)
				translationField.AddChild("a", "href", TranslationToadlet.TOADLET_URL+"?remove=" + key + (showEverything ? "" : "&toTranslateOnly")).AddChild("small", L10n("bracketRemoveOverride"));
		}
		
		return translationField;
	}
	
	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("TranslationToadlet."+key);
	}
	
	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("TranslationToadlet."+key, new string[] { pattern }, new string[] { value });
	}

	public override string Path() {
		return TOADLET_URL;
	}
}
