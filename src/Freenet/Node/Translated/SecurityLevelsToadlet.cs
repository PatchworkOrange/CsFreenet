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
using AlreadySetPasswordException = Freenet.Node.Node.AlreadySetPasswordException;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using OperatingSystem = Freenet.Support.IO.FileUtil.OperatingSystem;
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
 * The security levels page.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 *
 */
public partial class SecurityLevelsToadlet : Toadlet {

	public const int MAX_PASSWORD_LENGTH = 1024;
	private readonly NodeClientCore core;
	private readonly Freenet.Node.Node node;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SecurityLevelsToadlet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	internal SecurityLevelsToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node, NodeClientCore core) : base(client) {
		this.core = core;
		this.node = node;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

		if(request.IsPartSet("seclevels")) {
			// Handle the security level changes.
			HTMLNode pageNode = null;
			HTMLNode content = null;
			HTMLNode ul = null;
			HTMLNode formNode = null;
			bool changedAnything = false;
			string configName = "security-levels.networkThreatLevel";
			string confirm = "security-levels.networkThreatLevel.confirm";
			string tryConfirm = "security-levels.networkThreatLevel.tryConfirm";
			string networkThreatLevel = request.GetPartAsStringFailsafe(configName, 128);
			NETWORK_THREAT_LEVEL newThreatLevel = SecurityLevels.ParseNetworkThreatLevel(networkThreatLevel);
			if(newThreatLevel != null) {
				if(newThreatLevel != node.GetSecurityLevels().GetNetworkThreatLevel()) {
					if(!request.IsPartSet(confirm) && !request.IsPartSet(tryConfirm)) {
						HTMLNode warning = node.GetSecurityLevels().GetConfirmWarning(newThreatLevel, confirm);
						if(warning != null) {
							PageNode page = ctx.GetPageMaker().GetPageNode(NodeL10n.GetBase().GetString("ConfigToadlet.fullTitle"), ctx);
							pageNode = page.GetOuterNode();
							content = page.GetContentNode();
							formNode = ctx.AddFormChild(content, ".", "configFormSecLevels");
							ul = formNode.AddChild("ul", "class", "config");
							HTMLNode seclevelGroup = ul.AddChild("li");

							seclevelGroup.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", configName, networkThreatLevel });
							HTMLNode infobox = seclevelGroup.AddChild("div", "class", "infobox infobox-information");
							infobox.AddChild("div", "class", "infobox-header", L10nSec("networkThreatLevelConfirmTitle", "mode", SecurityLevels.LocalisedName(newThreatLevel)));
							HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
							infoboxContent.AddChild(warning);
							infoboxContent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", tryConfirm, "on" });
						} else {
							// Apply immediately, no confirm needed.
							node.GetSecurityLevels().SetThreatLevel(newThreatLevel);
							changedAnything = true;
						}
					} else if(request.IsPartSet(confirm)) {
						// Apply immediately, user confirmed it.
						node.GetSecurityLevels().SetThreatLevel(newThreatLevel);
						changedAnything = true;
					}
				}
			}

			configName = "security-levels.physicalThreatLevel";
			confirm = "security-levels.physicalThreatLevel.confirm";
			tryConfirm = "security-levels.physicalThreatLevel.tryConfirm";
			string physicalThreatLevel = request.GetPartAsStringFailsafe(configName, 128);
			PHYSICAL_THREAT_LEVEL newPhysicalLevel = SecurityLevels.ParsePhysicalThreatLevel(physicalThreatLevel);
			PHYSICAL_THREAT_LEVEL oldPhysicalLevel = core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel();
			if(logMINOR) Logger.Minor(this, "New physical threat level: "+newPhysicalLevel+" old = "+node.GetSecurityLevels().GetPhysicalThreatLevel());
			if(newPhysicalLevel != null) {
				if(newPhysicalLevel == oldPhysicalLevel && newPhysicalLevel == PHYSICAL_THREAT_LEVEL.HIGH) {
					string password = request.GetPartAsStringFailsafe("masterPassword", MAX_PASSWORD_LENGTH);
					string oldPassword = request.GetPartAsStringFailsafe("oldPassword", MAX_PASSWORD_LENGTH);
					string confirmPassword = request.GetPartAsStringFailsafe("confirmMasterPassword", MAX_PASSWORD_LENGTH);
					if (!oldPassword.JIsEmpty() && !confirmPassword.JIsEmpty() && !password.JIsEmpty() && password.JEquals(confirmPassword)) {
						try {
							core.GetNode().ChangeMasterPassword(oldPassword, password, false);
						} catch (MasterKeysWrongPasswordException e) {
							SendChangePasswordForm(ctx, true, false, newPhysicalLevel.Name());
							return;
						} catch (MasterKeysFileSizeException e) {
							SendPasswordFileCorruptedPage(e.IsTooBig(), ctx, false, true);
							if(changedAnything)
								core.StoreConfig();
							return;
						} catch (AlreadySetPasswordException e) {
							SendChangePasswordForm(ctx, false, true, newPhysicalLevel.Name());
							if(changedAnything)
								core.StoreConfig();
							return;
						}
					} else if (!password.JIsEmpty() || !oldPassword.JIsEmpty() || !confirmPassword.JIsEmpty()) {
						SendChangePasswordForm(ctx, false, true, newPhysicalLevel.Name());
						if(changedAnything)
							core.StoreConfig();
						return;
					}
				}
				if(newPhysicalLevel != oldPhysicalLevel) {
					// No confirmation for changes to physical threat level.
					if(newPhysicalLevel == PHYSICAL_THREAT_LEVEL.HIGH && node.GetSecurityLevels().GetPhysicalThreatLevel() != newPhysicalLevel) {
						// Check for password
						string password = request.GetPartAsStringFailsafe("masterPassword", MAX_PASSWORD_LENGTH);
						string confirmPassword = request.GetPartAsStringFailsafe("confirmMasterPassword", MAX_PASSWORD_LENGTH);
						if (!password.JIsEmpty() && !confirmPassword.JIsEmpty() && password.JEquals(confirmPassword)) {
							try {
								if(oldPhysicalLevel == PHYSICAL_THREAT_LEVEL.NORMAL || oldPhysicalLevel == PHYSICAL_THREAT_LEVEL.LOW)
									core.GetNode().ChangeMasterPassword("", password, false);
								else
									core.GetNode().SetMasterPassword(password, false);
							} catch (AlreadySetPasswordException e) {
								SendChangePasswordForm(ctx, false, false, newPhysicalLevel.Name());
								return;
							} catch (MasterKeysWrongPasswordException e) {
								Console.Error.WriteLine("Wrong password!");
								PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordPageTitle"), ctx);
								HTMLNode contentNode = page.GetContentNode();

								content = ctx.GetPageMaker().GetInfobox("infobox-error",
										L10nSec("passwordWrongTitle"), contentNode, "wrong-password", true).
										AddChild("div", "class", "infobox-content");
								SecurityLevelsToadlet.GeneratePasswordFormPage(true, ctx.GetContainer(), content, false, false, true, newPhysicalLevel.Name(), null);
								AddBackToSeclevelsLink(content);
								WriteHTMLReply(ctx, 200, "OK", page.Generate());
								if(changedAnything)
									core.StoreConfig();
								return;
							} catch (MasterKeysFileSizeException e) {
								SendPasswordFileCorruptedPage(e.IsTooBig(), ctx, false, true);
								if(changedAnything)
									core.StoreConfig();
								return;
							}
						} else {
							if (password.JIsEmpty() || confirmPassword.JIsEmpty()) {
								SendPasswordPage(ctx, true, newPhysicalLevel.Name());
							} else {
								SendPasswordPageMismatch(ctx, newPhysicalLevel.Name());
							}
							if(changedAnything)
								core.StoreConfig();
							return;
						}
					}
					if((newPhysicalLevel == PHYSICAL_THREAT_LEVEL.LOW || newPhysicalLevel == PHYSICAL_THREAT_LEVEL.NORMAL) &&
							oldPhysicalLevel == PHYSICAL_THREAT_LEVEL.HIGH) {
						// Check for password
						string password = request.GetPartAsStringFailsafe("masterPassword", SecurityLevelsToadlet.MAX_PASSWORD_LENGTH);
						if (!password.JIsEmpty()) {
							// This is actually the OLD password ...
							try {
								core.GetNode().ChangeMasterPassword(password, "", false);
							} catch (IOException e) {
								if(!core.GetNode().GetMasterPasswordFile().JExists()) {
									// Ok.
									Console.WriteLine("Master password file no longer exists, assuming this is deliberate");
								} else {
									Console.Error.WriteLine("Cannot change password as cannot write new passwords file: "+e);
									e.PrintStackTrace();
									string msg = "<html><head><title>"+L10nSec("cantWriteNewMasterKeysFileTitle")+
										"</title></head><body><h1>"+L10nSec("cantWriteNewMasterKeysFileTitle")+"</h1><p>"+L10nSec("cantWriteNewMasterKeysFile")+"<pre>";
									StringWriter sw = new StringWriter();
									PrintWriter pw = new PrintWriter(sw);
									e.PrintStackTrace(pw);
									pw.Flush();
									msg = msg + sw.ToString() + "</pre></body></html>";
									WriteHTMLReply(ctx, 500, "Internal Error", msg);
									if(changedAnything)
										core.StoreConfig();
									return;
								}
							} catch (MasterKeysWrongPasswordException e) {
								Console.Error.WriteLine("Wrong password!");
								PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordForDecryptTitle"), ctx);
								HTMLNode contentNode = page.GetContentNode();

								content = ctx.GetPageMaker().GetInfobox("infobox-error",
										L10nSec("passwordWrongTitle"), contentNode, "wrong-password", true).
										AddChild("div", "class", "infobox-content");

								SecurityLevelsToadlet.GeneratePasswordFormPage(true, ctx.GetContainer(), content, false, true, false, newPhysicalLevel.Name(), null);

								AddBackToSeclevelsLink(content);

								WriteHTMLReply(ctx, 200, "OK", page.Generate());
								if(changedAnything)
									core.StoreConfig();
								return;
							} catch (MasterKeysFileSizeException e) {
								SendPasswordFileCorruptedPage(e.IsTooBig(), ctx, false, true);
								if(changedAnything)
									core.StoreConfig();
								return;
							} catch (AlreadySetPasswordException e) {
								SendChangePasswordForm(ctx, false, true, newPhysicalLevel.Name());
								if(changedAnything)
									core.StoreConfig();
								return;
							}
						} else if(core.GetNode().GetMasterPasswordFile().JExists()) {
							// We need the old password
							PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordForDecryptTitle"), ctx);
							HTMLNode contentNode = page.GetContentNode();

							content = ctx.GetPageMaker().GetInfobox("infobox-error",
									L10nSec("passwordForDecryptTitle"), contentNode, "password-prompt", false).
									AddChild("div", "class", "infobox-content");

							if (password.JIsEmpty()) {
								content.AddChild("p", L10nSec("passwordNotZeroLength"));
							}

							SecurityLevelsToadlet.GeneratePasswordFormPage(false, ctx.GetContainer(), content, false, true, false, newPhysicalLevel.Name(), null);

							AddBackToSeclevelsLink(content);

							WriteHTMLReply(ctx, 200, "OK", page.Generate());
							if(changedAnything)
								core.StoreConfig();
							return;

						}

					}
					if(newPhysicalLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM) {
						try {
							core.GetNode().KillMasterKeysFile();
						} catch (IOException e) {
							SendCantDeleteMasterKeysFile(ctx, newPhysicalLevel.Name());
							return;
						}
					}
					node.GetSecurityLevels().SetThreatLevel(newPhysicalLevel);
					changedAnything = true;
				}
			}

			if(changedAnything)
				core.StoreConfig();

			if(pageNode != null) {
				formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "seclevels", "on" });
				formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", L10n("apply")});
				formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "reset",  L10n("undo")});
				WriteHTMLReply(ctx, 200, "OK", pageNode.Generate());
				return;
			} else {
				MultiValueTable<string, string> headers = MultiValueTable.From("Location", "/seclevels/");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				return;
			}
		} else {

			if(request.IsPartSet("masterPassword")) {
				string masterPassword = request.GetPartAsStringFailsafe("masterPassword", 1024);
				if (masterPassword.JIsEmpty()) {
					SendPasswordPage(ctx, true, null);
					return;
				}
				Console.Error.WriteLine("Setting master password");
				try {
					node.SetMasterPassword(masterPassword, false);
				} catch (AlreadySetPasswordException e) {
					Console.Error.WriteLine("Already set master password");
					Logger.Error(this, "Already set master password");
					MultiValueTable<string,string> headers = MultiValueTable.From("Location", "/");
					ctx.SendReplyHeaders(302, "Found", headers, null, 0);
					return;
				} catch (MasterKeysWrongPasswordException e) {
					SendPasswordFormPage(true, ctx);
					return;
				} catch (MasterKeysFileSizeException e) {
					SendPasswordFileCorruptedPage(e.IsTooBig(), ctx, false, false);
					return;
				}
				MultiValueTable<string,string> headers_2 = new MultiValueTable<string,string>();
				if(request.IsPartSet("redirect")) {
					string to = request.GetPartAsStringFailsafe("redirect", 100);
					if(to.JStartsWith("/")) {
						headers_2.JPut("Location", to);
						ctx.SendReplyHeaders(302, "Found", headers_2, null, 0);
						return;
					}
				}
				headers_2.JPut("Location", "/");
				ctx.SendReplyHeaders(302, "Found", headers_2, null, 0);
				return;
			}

			try {
				throw new RedirectException("/seclevels/");
			} catch (URISyntaxException e) {
				// Impossible
			}
		}

		MultiValueTable<string,string> headers_1 = MultiValueTable.From("Location", "/");
		ctx.SendReplyHeaders(302, "Found", headers_1, null, 0);
	}

	private void SendCantDeleteMasterKeysFile(IToadletContext ctx, string physicalSecurityLevel) {
		HTMLNode pageNode = SendCantDeleteMasterKeysFileInner(ctx, node.GetMasterPasswordFile().GetPath(), false, physicalSecurityLevel, this.node);
		WriteHTMLReply(ctx, 200, "OK", pageNode.Generate());
	}

	public static void SendCantDeleteMasterKeysFileInner(PageHelper helper, string filename, string physicalSecurityLevel) {
		HTMLNode contentNode = helper.GetPageContent(L10nSec("cantDeletePasswordFileTitle"));
		HTMLNode content = helper.GetInfobox("infobox-error",
		        L10nSec("cantDeletePasswordFileTitle"), contentNode, "password-error", true).
		        AddChild("div", "class", "infobox-content");
		HTMLNode form = helper.AddFormChild(content, "/wizard/", "masterPasswordForm");
		SendCantDeleteMasterKeysFileInner(content, form, filename, physicalSecurityLevel);
	}

	public static HTMLNode SendCantDeleteMasterKeysFileInner(IToadletContext ctx, string filename, bool forFirstTimeWizard, string physicalSecurityLevel, Freenet.Node.Node node) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("cantDeletePasswordFileTitle"), ctx);
		HTMLNode pageNode = page.GetOuterNode();
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
				L10nSec("cantDeletePasswordFileTitle"), contentNode, "password-error", true).
				AddChild("div", "class", "infobox-content");

		HTMLNode form = forFirstTimeWizard ? ctx.AddFormChild(content, "/wizard/", "masterPasswordForm") :
			ctx.AddFormChild(content, "/seclevels/", "masterPasswordForm");

		SendCantDeleteMasterKeysFileInner(content, form, filename, physicalSecurityLevel);
		return pageNode;
	}

	private static void SendCantDeleteMasterKeysFileInner(HTMLNode content, HTMLNode form, string filename, string physicalSecurityLevel) {
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "hidden", "security-levels.physicalThreatLevel", physicalSecurityLevel });
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "hidden", "seclevels", "true" });

		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "tryAgain", L10nSec("cantDeletePasswordFileButton") });

		content.AddChild("p", L10nSec("cantDeletePasswordFile", "filename", filename));
	}

	/** Send a form asking the user to change the password.
	 * @throws IOException
	 * @throws ToadletContextClosedException */
	private void SendChangePasswordForm(IToadletContext ctx, bool wrongPassword, bool emptyPassword, string physicalSecurityLevel) {

		// Must set a password!
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("changePasswordTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
				L10nSec("changePasswordTitle"), contentNode, "password-change", true).
				AddChild("div", "class", "infobox-content");

		if(emptyPassword) {
			content.AddChild("p", L10nSec("passwordNotZeroLength"));
		}

		if(wrongPassword) {
			content.AddChild("p", L10nSec("wrongOldPassword"));
		}

		HTMLNode form = ctx.AddFormChild(content, Path(), "changePasswordForm");

		AddPasswordChangeForm(form);

		if(physicalSecurityLevel != null) {
			form.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "security-levels.physicalThreatLevel", physicalSecurityLevel });
			form.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "seclevels", "true" });
		}
		AddBackToSeclevelsLink(content);

		WriteHTMLReply(ctx, 200, "OK", page.Generate());

	}

	private void SendPasswordPage(IToadletContext ctx, bool emptyPassword, string threatlevel) {

		// Must set a password!
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("setPasswordTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
				L10nSec("setPasswordTitle"), contentNode, "password-prompt", false).
				AddChild("div", "class", "infobox-content");

		if(emptyPassword) {
			content.AddChild("p", L10nSec("passwordNotZeroLength"));
		}

		SecurityLevelsToadlet.GeneratePasswordFormPage(false, ctx.GetContainer(), content, false, false, true, threatlevel, null);

		AddBackToSeclevelsLink(content);

		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private static void AddBackToSeclevelsLink(HTMLNode content) {
		content.AddChild("p").AddChild("a", "href", PATH, L10nSec("backToSecurityLevels"));
	}

    public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

		PageNode page = ctx.GetPageMaker().GetPageNode(NodeL10n.GetBase().GetString("SecurityLevelsToadlet.fullTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		DrawSecurityLevelsPage(contentNode, ctx);

		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private void DrawSecurityLevelsPage(HTMLNode contentNode, IToadletContext ctx) {
		HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		infobox.AddChild("div", "class", "infobox-header", L10nSec("title"));
		HTMLNode configNode = infobox.AddChild("div", "class", "infobox-content");
		HTMLNode formNode = ctx.AddFormChild(configNode, ".", "configFormSecLevels");
		// Network security level
		formNode.AddChild("div", "class", "configprefix", L10nSec("networkThreatLevelShort"));
		HTMLNode ul = formNode.AddChild("ul", "class", "config");
		HTMLNode seclevelGroup = ul.AddChild("li");
		seclevelGroup.AddChild("#", L10nSec("networkThreatLevel.opennetIntro"));

		NETWORK_THREAT_LEVEL networkLevel = node.GetSecurityLevels().GetNetworkThreatLevel();

		HTMLNode p = seclevelGroup.AddChild("p");
		p.AddChild("b", L10nSec("networkThreatLevel.opennetLabel"));
		p.AddChild("#", ": "+L10nSec("networkThreatLevel.opennetExplain"));
		HTMLNode div = seclevelGroup.AddChild("div", "class", "opennetDiv");
		
		string controlName = "security-levels.networkThreatLevel";
		foreach (NETWORK_THREAT_LEVEL level in NETWORK_THREAT_LEVEL.GetOpennetValues()) {
			HTMLNode input;
			if (level == networkLevel) {
				input = div.AddChild("p").AddChild("input",
					new string[] { "type", "checked", "name", "value", "id" },
					new string[] { "radio", "on", controlName, level.Name(), controlName + level.Name() });
			} else {
				input = div.AddChild("p").AddChild("input",
					new string[] { "type", "name", "value", "id" },
					new string[] { "radio", controlName, level.Name(), controlName + level.Name() });
			}
			input.AddChild("label",
				new string[] { "for" },
				new string[] { controlName + level.Name() }
				).AddChild("b", L10nSec("networkThreatLevel.name."+level));
			input.AddChild("#", ": ");
			NodeL10n.GetBase().AddL10nSubstitution(input, "SecurityLevels.networkThreatLevel.choice."+level, new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			HTMLNode inner = input.AddChild("p").AddChild("i");

			NodeL10n.GetBase().AddL10nSubstitution(inner, "SecurityLevels.networkThreatLevel.desc."+level, new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
		}

		p = seclevelGroup.AddChild("p");
		p.AddChild("b", L10nSec("networkThreatLevel.darknetLabel"));
		p.AddChild("#", ": "+L10nSec("networkThreatLevel.darknetExplain"));
		div = seclevelGroup.AddChild("div", "class", "darknetDiv");
		
		foreach (NETWORK_THREAT_LEVEL level in NETWORK_THREAT_LEVEL.GetDarknetValues()) {
			HTMLNode input;
			if(level == networkLevel) {
				input = div.AddChild("p").AddChild("input",
					new string[] { "type", "checked", "name", "value", "id" },
					new string[] { "radio", "on", controlName, level.Name(), controlName + level.Name() });
			} else {
				input = div.AddChild("p").AddChild("input",
					new string[] { "type", "name", "value", "id" },
					new string[] { "radio", controlName, level.Name(), controlName + level.Name() });
			}
			input.AddChild("label",
				new string[] { "for" },
				new string[] { controlName + level.Name() }
				).AddChild("b", L10nSec("networkThreatLevel.name."+level));
			input.AddChild("#", ": ");
			NodeL10n.GetBase().AddL10nSubstitution(input, "SecurityLevels.networkThreatLevel.choice."+level, new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			HTMLNode inner = input.AddChild("p").AddChild("i");
			NodeL10n.GetBase().AddL10nSubstitution(inner, "SecurityLevels.networkThreatLevel.desc."+level, new string[] { "bold", "link" },
					new HTMLNode[] { HTMLNode.STRONG, HTMLNode.Link("/wizard/?step=OPENNET") });
		}
		seclevelGroup.AddChild("p").AddChild("b", L10nSec("networkThreatLevel.opennetFriendsWarning"));

		// Physical security level
		formNode.AddChild("div", "class", "configprefix", L10nSec("physicalThreatLevelShort"));
		ul = formNode.AddChild("ul", "class", "config");
		seclevelGroup = ul.AddChild("li");
		seclevelGroup.AddChild("#", L10nSec("physicalThreatLevel"));
		
		NodeL10n.GetBase().AddL10nSubstitution(seclevelGroup.AddChild("p").AddChild("i"), "SecurityLevels.physicalThreatLevelFDE",
		        new string[]{"bold", "link"},
		        new HTMLNode[]{HTMLNode.STRONG,
		                HTMLNode.LinkInNewWindow(Freenet.Clients.Http.ExternalLinkToadlet.Escape(L10nSec("physicalThreatLevelFDELink")))});
		HTMLNode swapWarning = seclevelGroup.AddChild("p").AddChild("i");
		OperatingSystem os = FileUtil.detectedOS;
		swapWarning.AddChild("#", NodeL10n.GetBase().GetString("SecurityLevels.physicalThreatLevelSwapfile",
		        "operatingSystem",
		        NodeL10n.GetBase().GetString("OperatingSystemName."+os.Name())));
		if(os == FileUtil.OperatingSystem.Windows) {
			swapWarning.AddChild("#", " " + WizardL10n.L10nSec("physicalThreatLevelSwapfileWindows"));
		}

		PHYSICAL_THREAT_LEVEL physicalLevel = node.GetSecurityLevels().GetPhysicalThreatLevel();

		controlName = "security-levels.physicalThreatLevel";
		foreach (PHYSICAL_THREAT_LEVEL level in PHYSICAL_THREAT_LEVEL.Values()) {
			HTMLNode input;
			if (level == physicalLevel) {
				input = seclevelGroup.AddChild("p").AddChild("input",
					new string[] { "type", "checked", "name", "value", "id" },
					new string[] { "radio", "on", controlName, level.Name(), controlName + level.Name() });
			} else {
				input = seclevelGroup.AddChild("p").AddChild("input",
					new string[] { "type", "name", "value", "id" },
					new string[] { "radio", controlName, level.Name(), controlName + level.Name() });
			}
			input.AddChild("label",
				new string[] { "for" },
				new string[] { controlName + level.Name() }
				).AddChild("b", L10nSec("physicalThreatLevel.name."+level));
			input.AddChild("#", ": ");
			NodeL10n.GetBase().AddL10nSubstitution(input, "SecurityLevels.physicalThreatLevel.choice."+level, new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			HTMLNode inner = input.AddChild("p").AddChild("i");
			NodeL10n.GetBase().AddL10nSubstitution(inner, "SecurityLevels.physicalThreatLevel.desc."+level, new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			if(level == PHYSICAL_THREAT_LEVEL.MAXIMUM && node.HasDatabase()) {
				inner.AddChild("b", " "+L10nSec("warningMaximumWillDeleteQueue"));
			}
			if(level == PHYSICAL_THREAT_LEVEL.HIGH) {
				if(physicalLevel == level) {
					AddPasswordChangeForm(inner);
				} else {
					p = inner.AddChild("p", L10nSec("setPassword"));
					GeneratePasswordConfirmationForm(inner);
				}
			}
		}

		// FIXME implement the rest, it should be very similar to the above.

		formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "seclevels", "on" });
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", L10n("apply")});
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "reset",  L10n("undo")});
	}

	private void AddPasswordChangeForm(HTMLNode inner) {
		HTMLNode table = inner.AddChild("table", "border", "0");
		HTMLNode row = table.AddChild("tr");
		HTMLNode cell = row.AddChild("td");
		cell.AddChild("label", "for", "oldPasswordBox", L10nSec("oldPasswordLabel"));
		cell = row.AddChild("td");
		cell.AddChild("input", new string[] { "id", "type", "name", "size" }, new string[] { "oldPasswordBox", "password", "oldPassword", "100" });
		row = table.AddChild("tr");
		row = table.AddChild("tr");
		cell = row.AddChild("td");
		cell.AddChild("label", "for", "newPasswordBox", L10nSec("newPasswordLabel"));
		cell = row.AddChild("td");
		cell.AddChild("input", new string[] { "id", "type", "name", "size" }, new string[] { "newPasswordBox", "password", "masterPassword", "100" });
		row = table.AddChild("tr");
		cell = row.AddChild("td");
		cell.AddChild("label", "for", "confirmPasswordBox", L10nSec("confirmNewPasswordLabel"));
		cell = row.AddChild("td");
		cell.AddChild("input", new string[] { "id", "type", "name", "size" }, new string[] { "confirmPasswordBox", "password", "confirmMasterPassword", "100" });
		HTMLNode p = inner.AddChild("p");
		p.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "changePassword", L10nSec("changePasswordButton") });
	}

	internal const string PATH = "/seclevels/";

	public override string Path() {
		return PATH;
	}

	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("ConfigToadlet." + @string);
	}

	private static string L10nSec(string key) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+key);
	}

	private static string L10nSec(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+key, pattern, value);
	}

	internal virtual void SendPasswordFileCorruptedPage(bool tooBig, IToadletContext ctx, bool forSecLevels, bool forFirstTimeWizard) {
		HTMLNode page = SendPasswordFileCorruptedPageInner(tooBig, ctx, forSecLevels, forFirstTimeWizard, node.GetMasterPasswordFile().GetPath(), node);
		WriteHTMLReply(ctx, 500, "Internal Server Error", page.Generate());
	}

	public static void SendPasswordFileCorruptedPageInner(PageHelper helper, string masterPasswordFile) {
		HTMLNode contentNode = helper.GetPageContent(L10nSec("passwordFileCorruptedTitle"));
		HTMLNode infoBox = helper.GetInfobox("infobox-error",
		        L10nSec("passwordFileCorruptedTitle"), contentNode, "password-error", false).
		        AddChild("div", "class", "infobox-content");
		SendPasswordFileCorruptedPageInner(infoBox, masterPasswordFile);
	}

	public static HTMLNode SendPasswordFileCorruptedPageInner(bool tooBig, IToadletContext ctx, bool forSecLevels, bool forFirstTimeWizard, string masterPasswordFile, Freenet.Node.Node node) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordFileCorruptedTitle"), ctx);
		HTMLNode pageNode = page.GetOuterNode();
		HTMLNode contentNode = page.GetContentNode();
		HTMLNode infoBox = ctx.GetPageMaker().GetInfobox("infobox-error",
		        L10nSec("passwordFileCorruptedTitle"), contentNode, "password-error", false).
		        AddChild("div", "class", "infobox-content");
		SendPasswordFileCorruptedPageInner(infoBox, masterPasswordFile);
		return pageNode;
	}

	/** Send a page asking what to do when the master password file has been corrupted.
	 * @param infoBox containing more information. Will be added to.
	 * @param masterPasswordFile path to master password file */
	private static void SendPasswordFileCorruptedPageInner(HTMLNode infoBox, string masterPasswordFile) {
		infoBox.AddChild("p", L10nSec("passwordFileCorrupted", "file", masterPasswordFile));

		AddHomepageLink(infoBox);

		AddBackToSeclevelsLink(infoBox);
	}

	/** Send a page asking for the master password.
	 * @param wasWrong If true, we want the master password because the user entered the wrong
	 * password.
	 * @param ctx
	 * @throws IOException
	 * @throws ToadletContextClosedException
	 */
	private void SendPasswordFormPage(bool wasWrong, IToadletContext ctx) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordPageTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
				wasWrong ? L10nSec("passwordWrongTitle") : L10nSec("enterPasswordTitle"), contentNode, "password-error", false).
				AddChild("div", "class", "infobox-content");

		GeneratePasswordFormPage(wasWrong, ctx.GetContainer(), content, false, false, false, null, null);

		AddHomepageLink(content);

		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	/** Send a page asking for the master password.
	* @param ctx
	* @throws IOException
	* @throws ToadletContextClosedException
	*/
	private void SendPasswordPageMismatch(IToadletContext ctx, string threatLevel) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10nSec("passwordPageTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
				L10nSec("setPasswordTitle"), contentNode, "password-error", false).AddChild("div", "class", "infobox-content");
		content.AddChild("p", L10nSec("passwordsDoNotMatch"));
		GeneratePasswordFormPage(false, ctx.GetContainer(), content, false, false, true, threatLevel, null);
		AddBackToSeclevelsLink(content);
		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	/**
	 * @param forFirstTimeWizard used to determine form target: wizard if in the wizard, this toadlet if not.
	 */
	public static void GeneratePasswordFormPage(bool wasWrong, IToadletContainer ctx, HTMLNode content, bool forFirstTimeWizard, bool forDowngrade, bool forUpgrade, string physicalSecurityLevel, string redirect) {

		string postTo = forFirstTimeWizard ? FirstTimeWizardToadlet.TOADLET_URL : SecurityLevelsToadlet.PATH;
		HTMLNode form = ctx.AddFormChild(content, postTo, "masterPasswordForm");
		GeneratePasswordFormPage(wasWrong, form, content, forDowngrade, forUpgrade, physicalSecurityLevel, redirect);
	}

	private static void GeneratePasswordConfirmationForm(HTMLNode formNode) {
		HTMLNode table = formNode.AddChild("table", "border", "0");
		HTMLNode row = table.AddChild("tr");
		HTMLNode cell = row.AddChild("td");
		cell.AddChild("label", "for", "passwordBox", L10nSec("passwordLabel"));
		cell = row.AddChild("td");
		cell.AddChild("input",
				new string[] { "id", "type", "name", "size" },
				new string[] { "passwordBox", "password", "masterPassword", "100" });
		row = table.AddChild("tr");
		row = table.AddChild("tr");
		cell = row.AddChild("td");
		cell.AddChild("label", "for", "confirmPasswordBox", L10nSec("confirmPasswordLabel"));
		cell = row.AddChild("td");
		cell.AddChild("input",
				new string[] { "id", "type", "name", "size" },
				new string[] { "confirmPasswordBox", "password", "confirmMasterPassword", "100"});
	}

	public static void GeneratePasswordFormPage(bool wasWrong, HTMLNode formNode, HTMLNode content, bool forDowngrade, bool forUpgrade, string physicalSecurityLevel, string redirect) {
		if (forDowngrade && !wasWrong) {
			content.AddChild("#", L10nSec("passwordForDecrypt"));
		} else if (wasWrong) {
			content.AddChild("#", L10nSec("passwordWrong"));
		} else if (forUpgrade) {
			content.AddChild("#", L10nSec("setPassword"));
		} else {
			content.AddChild("#", L10nSec("enterPassword"));
		}

		//Creates a table for password prompt and the confirmation box.
		if (forUpgrade) {
			GeneratePasswordConfirmationForm(formNode);
		} else {
			formNode.AddChild("label", "for", "passwordBox", L10nSec("passwordLabel"));
			formNode.AddChild("input",
					new string[] { "id", "type", "name", "size" },
					new string[] { "passwordBox", "password", "masterPassword", "100" });
		}

		if(physicalSecurityLevel != null) {
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "security-levels.physicalThreatLevel", physicalSecurityLevel });
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "seclevels", "true" });
		}
		if(redirect != null) {
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "redirect", redirect });
		}
		formNode.AddChild("input",
		        new string[] { "type", "value" },
		        new string[] { "submit", L10nSec("passwordSubmit") });
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
