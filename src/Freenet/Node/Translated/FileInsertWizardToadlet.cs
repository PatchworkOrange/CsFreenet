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
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using ResultHandling = Freenet.Clients.Http.ContentFilterToadlet.ResultHandling;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class FileInsertWizardToadlet : Toadlet, ILinkEnabledCallback {

	protected internal FileInsertWizardToadlet (IHighLevelSimpleClient client, NodeClientCore clientCore) : base(client) {
		this.core = clientCore;
	}

	internal NodeClientCore core;
	
	// IMHO there isn't much point synchronizing these.
	private bool rememberedLastTime;
	private bool wasCanonicalLastTime;
	
	internal const string PATH = "/insertfile/";
	
	public override string Path() {
		return PATH;
	}
	
	public virtual void ReportCanonicalInsert() {
		rememberedLastTime = true;
		wasCanonicalLastTime = true;
	}
	
	public virtual void ReportRandomInsert() {
		rememberedLastTime = true;
		wasCanonicalLastTime = false;
	}
	
	public override void HandleMethodGET (JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	        {

//		// We ensure that we have a FCP server running
//		if(!fcp.enabled){
//			writeError(NodeL10n.getBase().getString("QueueToadlet.fcpIsMissing"), NodeL10n.getBase().getString("QueueToadlet.pleaseEnableFCP"), ctx, false);
//			return;
//		}
//		if(!core.hasLoadedQueue()) {
//			writeError(NodeL10n.getBase().getString("QueueToadlet.notLoadedYetTitle"), NodeL10n.getBase().getString("QueueToadlet.notLoadedYet"), ctx, false);
//			return;
//		}

		if (container.PublicGatewayMode() && !ctx.IsAllowedFullAccess()) {
		    SendUnauthorizedPage(ctx);
			return;
		}
		
		PageMaker pageMaker = ctx.GetPageMaker();

		PageNode page = pageMaker.GetPageNode(L10n("pageTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		/* add alert summary box */
		if (ctx.IsAllowedFullAccess()) contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		contentNode.AddChild(CreateInsertBox(pageMaker, ctx, ctx.IsAdvancedModeEnabled()));
		if(ctx.IsAdvancedModeEnabled())
			contentNode.AddChild(CreateFilterBox(pageMaker, ctx));
		
		WriteHTMLReply(ctx, 200, "OK", null, page.Generate());
	}
	
	private HTMLNode CreateInsertBox (PageMaker pageMaker, IToadletContext ctx, bool isAdvancedModeEnabled) {
		/* the insert file box */
		InfoboxNode infobox = pageMaker.GetInfobox(
		        NodeL10n.GetBase().GetString("QueueToadlet.insertFile"), "insert-queue", true);
		HTMLNode insertBox = infobox.GetOuterNode();
		HTMLNode insertContent = infobox.GetContentNode();
		insertContent.AddChild("p", L10n("insertIntro"));
		NETWORK_THREAT_LEVEL seclevel = core.GetNode().GetSecurityLevels().GetNetworkThreatLevel();
		HTMLNode insertForm = ctx.AddFormChild(insertContent, QueueToadlet.PATH_UPLOADS, "queueInsertForm");
		bool preselectSsk = (!rememberedLastTime && seclevel != NETWORK_THREAT_LEVEL.LOW)
				|| (rememberedLastTime && !wasCanonicalLastTime)
				|| seclevel == NETWORK_THREAT_LEVEL.MAXIMUM;
		HTMLNode input = insertForm.AddChild("input",
		        new string[] { "type", "name", "value", "id" },
		        new string[] { "radio", "keytype", "CHK", "keytypeChk" });
		if (!preselectSsk) {
			input.AddAttribute("checked", "checked");
		}
		insertForm.AddChild("label",
		        new string[] { "for" },
		        new string[] { "keytypeChk" }
		        ).AddChild("b", L10n("insertCanonicalTitle"));
		insertForm.AddChild("#", ": "+L10n("insertCanonical"));
		if(isAdvancedModeEnabled)
			insertForm.AddChild("#", " "+L10n("insertCanonicalAdvanced"));
		insertForm.AddChild("br");
		input = insertForm.AddChild("input",
		        new string[] { "type", "name", "value", "id" },
		        new string[] { "radio", "keytype", "SSK", "keytypeSsk" });
		if (preselectSsk) {
			input.AddAttribute("checked", "checked");
		}
		insertForm.AddChild("label",
            new string[] { "for" },
            new string[] { "keytypeSsk" }
            ).AddChild("b", L10n("insertRandomTitle"));
		insertForm.AddChild("#", ": "+L10n("insertRandom"));
		if(isAdvancedModeEnabled)
			insertForm.AddChild("#", " "+L10n("insertRandomAdvanced"));
		if (isAdvancedModeEnabled) {
			insertForm.AddChild("br");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "value", "id" },
			        new string[] { "radio", "keytype", "specify", "keytypeSpecify" });
			insertForm.AddChild("label",
              new string[] { "for" },
              new string[] { "keytypeSpecify" }
              ).AddChild("b", L10n("insertSpecificKeyTitle"));
			insertForm.AddChild("#", ": "+L10n("insertSpecificKey")+" ");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "text", "key", "KSK@" });
		}
		if (isAdvancedModeEnabled) {
			insertForm.AddChild("br");
			insertForm.AddChild("br");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "checked", "id" },
			        new string[] { "checkbox", "compress", "checked", "checkboxCompress" });
			insertForm.AddChild("label",
              new string[] { "for" },
              new string[] { "checkboxCompress" },
              ' ' + NodeL10n.GetBase().GetString("QueueToadlet.insertFileCompressLabel"));
		} else {
			insertForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "compress", "true" });
		}
		if(isAdvancedModeEnabled) {
			insertForm.AddChild("br");
			insertForm.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.compatModeLabel")+": ");
			HTMLNode select = insertForm.AddChild("select", "name", "compatibilityMode");
			foreach (CompatibilityMode mode in InsertContext.CompatibilityMode.Values()) {
				if(mode == CompatibilityMode.COMPAT_UNKNOWN) continue;
				// FIXME l10n???
				HTMLNode option = select.AddChild("option", "value", mode.Name(),
				        NodeL10n.GetBase().GetString("InsertContext.CompatibilityMode."+mode.Name()));
				if (mode == CompatibilityMode.COMPAT_DEFAULT) option.AddAttribute("selected", "");
			}
			insertForm.AddChild("br");
			insertForm.AddChild("#", L10n("splitfileCryptoKeyLabel")+": ");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "maxlength" },
			        new string[] { "text", "overrideSplitfileKey", "64" });
		}
		insertForm.AddChild("br");
		insertForm.AddChild("br");
		// Local file browser
		if (ctx.IsAllowedFullAccess()) {
			insertForm.AddChild("#",
			        NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseLabel")+": ");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "submit", "insert-local",
			                NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseButton") + "..." });
			insertForm.AddChild("br");
		}
		insertForm.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.insertFileLabel") + ": ");
		insertForm.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "file", "filename", "" });
		insertForm.AddChild("#", " \u00a0 ");
		insertForm.AddChild("input", 
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "insert",
		                NodeL10n.GetBase().GetString("QueueToadlet.insertFileInsertFileLabel") });
		insertForm.AddChild("#", " \u00a0 ");
		
		return insertBox;
	}
	
	private HTMLNode CreateFilterBox (PageMaker pageMaker, IToadletContext ctx) {
		/* the insert file box */
		InfoboxNode infobox = pageMaker.GetInfobox(
		        L10n("previewFilterFile"), "insert-queue", true);
		HTMLNode insertBox = infobox.GetOuterNode();
		HTMLNode insertContent = infobox.GetContentNode();
		HTMLNode insertForm = ctx.AddFormChild(insertContent, ContentFilterToadlet.PATH, "filterPreviewForm");
	    insertForm.AddChild("#", L10n("filterFileLabel"));
	    insertForm.AddChild("br");
	    insertForm.AddChild("br");
        
        // apply read filter, write filter, or both
        //TODO: radio buttons to select, once ContentFilter supports write filtering
	    insertForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "hidden", "filter-operation", FilterOperation.BOTH.ToString() });

        // display in browser or save to disk
	    insertForm.AddChild("input",
                new string[] { "type", "name", "value", "id" },
                new string[] { "radio", "result-handling", ResultHandling.DISPLAY.ToString(), "resHandlingDisplay" });
	    insertForm.AddChild("label",
                new string[] { "for" },
                new string[] { "resHandlingDisplay" },
                ContentFilterToadlet.L10n("displayResultLabel"));
	    insertForm.AddChild("br");
	    insertForm.AddChild("input",
                new string[] { "type", "name", "value", "id" },
                new string[] { "radio", "result-handling", ResultHandling.SAVE.ToString(), "resHandlingSave" });
	    insertForm.AddChild("label",
                new string[] { "for" },
                new string[] { "resHandlingSave" },
                ContentFilterToadlet.L10n("saveResultLabel"));
	    insertForm.AddChild("br");
	    insertForm.AddChild("br");
        
        // mime type
        insertForm.AddChild("#", ContentFilterToadlet.L10n("mimeTypeLabel") + ": ");
        insertForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "text", "mime-type", "" });
        insertForm.AddChild("br");
        insertForm.AddChild("#", ContentFilterToadlet.L10n("mimeTypeText"));
        insertForm.AddChild("br");
        insertForm.AddChild("br");
        
		// Local file browser
		if (ctx.IsAllowedFullAccess()) {
			insertForm.AddChild("#",
			        NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseLabel")+": ");
			insertForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "submit", "filter-local",
			                NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseButton") + "..." });
			insertForm.AddChild("br");
		}
		insertForm.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.insertFileLabel") + ": ");
		insertForm.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "file", "filename", "" });
		insertForm.AddChild("#", " \u00a0 ");
        
	    insertForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "submit", "filter-upload",
                        ContentFilterToadlet.L10n("filterFileFilterLabel") });
	    return insertBox;
	}
	
	internal virtual string L10n (string key) {
		return NodeL10n.GetBase().GetString("FileInsertWizardToadlet."+key);
	}
	
	internal virtual string L10n (string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("FileInsertWizardToadlet."+key, pattern, value);
	}

	public virtual bool IsEnabled (IToadletContext ctx) {
		return (!container.PublicGatewayMode()) || ((ctx != null) && ctx.IsAllowedFullAccess());
	}
}
