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
using RenderParameters = Freenet.Clients.Http.PageMaker.RenderParameters;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * Provides a page content node, forms, and InfoBoxes. Used to wrap ToadletContext access away from Wizard Steps.
 * A new one should be constructed each time a step is run.
 */
public partial class PageHelper {

	private readonly IToadletContext toadletContext;
	private readonly PersistFields persistFields;
	private readonly FirstTimeWizardToadlet.WIZARD_STEP step;
	private PageNode pageNode;

	public PageHelper(IToadletContext ctx, PersistFields persistFields, FirstTimeWizardToadlet.WIZARD_STEP step) {
		this.toadletContext = ctx;
		this.persistFields = persistFields;
		this.step = step;
	}

	/**
	 * Generates a PageMaker with the appropriate arguments for the wizard. (Ex hiding status and nav bars)
	 * This is so that steps can determine their page title at runtime instead of being limited to one. This is
	 * needed for the physical security page.
	 * @param title desired page title
	 * @return Content HTMLNode to add content to
	 */
	public virtual HTMLNode GetPageContent(string title) {
		pageNode = toadletContext.GetPageMaker().GetPageNode(title, toadletContext, new RenderParameters().RenderNavigationLinks(false).RenderStatus(false));
		return pageNode.GetContentNode();
	}

	/**
	 * After getPageContent has been called, returns page outer HTMLNode.
	 * <p>
	 * If you are getting the outer node with the sole purpose of generating
	 * its HTML, use {@link #generate()} instead.
	 *
	 * @return page outer node used to render entire page.
	 */
	public virtual HTMLNode GetPageOuter() {
		if (pageNode == null) {
			throw new NullReferenceException("pageNode was not initialized. getPageContent must be called first.");
		}
		return pageNode.GetOuterNode();
	}

	/**
	 * Generates the page’s HTML.
	 * <p>
	 * {@link #getPageContent(String)} must be called before this method.
	 *
	 * @return The page’s HTML
	 */
	public virtual string Generate() {
		if (pageNode == null) {
			throw new NullReferenceException("pageNode was not initialized. getPageContent must be called first.");
		}
		return pageNode.Generate();
	}

	public virtual HTMLNode GetInfobox(string category, string header, HTMLNode parent, string title, bool isUnique) {
		return toadletContext.GetPageMaker().GetInfobox(category, header, parent, title, isUnique);
	}

	public virtual HTMLNode AddFormChild(HTMLNode parentNode, string target, string id) {
		return AddFormChild(parentNode, target, id, true);
	}

	/**
	 * Generates a form that includes persistence for inter-step fields. This is currently opennet, preset, and step.
	 * Opennet is whether the user enabled opennet, preset is what preset they're using, and step is what POST step
	 * will be used to process the form.
	 * @param parentNode node to add form to
	 * @param target where form should POST to
	 * @param id ID attribute (in HTML) of form
	 * @param includeOpennet whether the opennet field should be persisted. False on the OPENNET step.
	 * @return form node to add buttons, inputs, and whatnot to.
	 */
	public virtual HTMLNode AddFormChild(HTMLNode parentNode, string target, string id, bool includeOpennet) {
		HTMLNode form = toadletContext.AddFormChild(parentNode, target, id);
		if (persistFields.IsUsingPreset()) {
			form.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "preset", persistFields.preset.Name() });
		}
		if (persistFields.IsSingleStep()) {
			form.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "singlestep", "true" });
		}
		if (includeOpennet) {
			form.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "opennet", JavaString.ValueOf(persistFields.opennet) });
		}
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "hidden", "step", step.Name() });
		return form;
	}
}
