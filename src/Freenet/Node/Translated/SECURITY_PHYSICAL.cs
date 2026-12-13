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
using OperatingSystem = Freenet.Support.IO.FileUtil.OperatingSystem;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * Allows the user to set the physical security level.
 */
public partial class SECURITY_PHYSICAL : IStep {

	private readonly NodeClientCore core;

	public partial class PASSWORD_PROMPT : JavaEnum<PASSWORD_PROMPT> {
	public static readonly PASSWORD_PROMPT SET_BLANK = new PASSWORD_PROMPT(0, "SET_BLANK");
	public static readonly PASSWORD_PROMPT DECRYPT_WRONG = new PASSWORD_PROMPT(1, "DECRYPT_WRONG");
	public static readonly PASSWORD_PROMPT DECRYPT_BLANK = new PASSWORD_PROMPT(2, "DECRYPT_BLANK");
	public static readonly PASSWORD_PROMPT SET_NO_MATCH = new PASSWORD_PROMPT(3, "SET_NO_MATCH");

	internal PASSWORD_PROMPT(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	/**
	 * Constructs a new SECURITY_PHYSICAL GET handler.
	 * @param core used to check or set the current security level and password.
	 */
	public SECURITY_PHYSICAL(NodeClientCore core) {
		this.core = core;
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {

		if (request.IsParameterSet("error")) {
			if (ErrorHandler(request, helper)) {
				//Error page generated successfully.
				return;
			}
			//Problem generating error page; generate default.
		}

		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("physicalSecurityPageTitle"));
		HTMLNode infoboxContent = helper.GetInfobox("infobox-normal",
		        WizardL10n.L10nSec("physicalThreatLevelShort"), contentNode, null, false);
		infoboxContent.AddChild("p", WizardL10n.L10nSec("physicalThreatLevel"));

		HTMLNode form = helper.AddFormChild(infoboxContent, ".", "physicalSecurityForm");
		HTMLNode div = form.AddChild("div", "class", "opennetDiv");
		string controlName = "security-levels.physicalThreatLevel";
		HTMLNode swapWarning = div.AddChild("p").AddChild("i");
		NodeL10n.GetBase().AddL10nSubstitution(swapWarning, "SecurityLevels.physicalThreatLevelTruecrypt",
		        new string[]{"bold", "truecrypt"},
		        new HTMLNode[]{HTMLNode.STRONG,
		                HTMLNode.LinkInNewWindow(Freenet.Clients.Http.ExternalLinkToadlet.Escape("http://www.truecrypt.org/"))});
		OperatingSystem os = FileUtil.detectedOS;
		div.AddChild("p", NodeL10n.GetBase().GetString("SecurityLevels.physicalThreatLevelSwapfile",
		        "operatingSystem",
		        NodeL10n.GetBase().GetString("OperatingSystemName."+os.Name())));
		if(os == FileUtil.OperatingSystem.Windows) {
			swapWarning.AddChild("#", " " + WizardL10n.L10nSec("physicalThreatLevelSwapfileWindows"));
		}
		foreach (SecurityLevels.PHYSICAL_THREAT_LEVEL level in SecurityLevels.PHYSICAL_THREAT_LEVEL.Values()) {
			HTMLNode input;
			input = div.AddChild("p").AddChild("input",
			        new string[] { "type", "name", "value", "id" },
			        new string[] { "radio", controlName, level.Name(), controlName + level.Name() });
			input.AddChild("label",
							new string[] { "for" },
							new string[] { controlName + level.Name() }
							).AddChild("b", WizardL10n.L10nSec("physicalThreatLevel.name." + level));
			input.AddChild("#", ": ");
			NodeL10n.GetBase().AddL10nSubstitution(input, "SecurityLevels.physicalThreatLevel.choice."+level, new string[] { "bold" }, new HTMLNode[] { HTMLNode.STRONG });
			if(level == SecurityLevels.PHYSICAL_THREAT_LEVEL.HIGH &&
			        core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel() != level) {
				// Add password form on high security if not already at high security.
				HTMLNode p = div.AddChild("p");
				p.AddChild("label", "for", "passwordBox", WizardL10n.L10nSec("setPasswordLabel")+":");
				p.AddChild("input", new string[] { "id", "type", "name" }, new string[] { "passwordBox", "password", "masterPassword" });
				// Confirm password box
				p.AddChild("label", "for", "confirmPasswordBox", WizardL10n.L10nSec("confirmPasswordLabel")+":");
				p.AddChild("input", new string[] { "id", "type", "name" }, new string[] { "confirmPasswordBox", "password", "confirmMasterPassword" });
			}
		}
		div.AddChild("#", WizardL10n.L10nSec("physicalThreatLevelEnd"));
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	/**
	 * Internal error handler wrapper with the hope of making the code more readable.
	 * @param request defines which error and information about it
	 * @param helper creates page, infoboxes, forms.
	 * @return whether an error page was successfully generated.
	 */
	private bool ErrorHandler(IHTTPRequest request, PageHelper helper) {
		string physicalThreatLevel = request.GetParam("newThreatLevel");
		SecurityLevels.PHYSICAL_THREAT_LEVEL newThreatLevel = SecurityLevels.ParsePhysicalThreatLevel(physicalThreatLevel);
		string error = request.GetParam("error");

		if (error.JEquals("pass")) {
			//Password prompt requested
			PASSWORD_PROMPT type;
			try {
				type = PASSWORD_PROMPT.ValueOf(request.GetParam("type"));
			}  catch (ArgumentException e) {
				//Render the default page if unable to parse password prompt type.
				return false;
			}

			string pageTitleKey;
			string infoboxTitleKey;
			bool forDowngrade;
			bool forUpgrade;
			bool wasWrong = type == PASSWORD_PROMPT.DECRYPT_WRONG;

			switch (type) {
				case var _ when type == Freenet.Clients.Http.Wizardsteps.SECURITY_PHYSICAL.PASSWORD_PROMPT.SET_BLANK:
					pageTitleKey = "passwordPageTitle";
					infoboxTitleKey = "enterPasswordTitle";
					forDowngrade = false;
					forUpgrade = true;
					break;
				case var _ when type == Freenet.Clients.Http.Wizardsteps.SECURITY_PHYSICAL.PASSWORD_PROMPT.DECRYPT_WRONG:
					pageTitleKey ="passwordForDecryptTitle";
					infoboxTitleKey = "passwordWrongTitle";
					forDowngrade = false;
					forUpgrade = false;
					break;
				case var _ when type == Freenet.Clients.Http.Wizardsteps.SECURITY_PHYSICAL.PASSWORD_PROMPT.DECRYPT_BLANK:
					pageTitleKey = "passwordForDecryptTitle";
					infoboxTitleKey = "passwordForDecryptTitle";
					forDowngrade = true;
					forUpgrade = false;
					break;
				case var _ when type == Freenet.Clients.Http.Wizardsteps.SECURITY_PHYSICAL.PASSWORD_PROMPT.SET_NO_MATCH:
					pageTitleKey = "passwordPageTitle";
					infoboxTitleKey = "enterPasswordTitle";
					forDowngrade = false;
					forUpgrade = true;
					break;
				default:
					//Unanticipated value for type!
					return false;
			}

			HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10nSec(pageTitleKey));

			HTMLNode content = helper.GetInfobox("infobox-error", WizardL10n.L10nSec(infoboxTitleKey),
			        contentNode, null, true);

			if (type == PASSWORD_PROMPT.SET_BLANK || type == PASSWORD_PROMPT.DECRYPT_BLANK) {
				content.AddChild("p", WizardL10n.L10nSec("passwordNotZeroLength"));
			} else if (type == PASSWORD_PROMPT.SET_NO_MATCH) {
				content.AddChild("p", WizardL10n.L10nSec("passwordsDoNotMatch"));
			}

			HTMLNode form = helper.AddFormChild(content, ".", "masterPasswordForm");

			SecurityLevelsToadlet.GeneratePasswordFormPage(wasWrong, form, content, forDowngrade, forUpgrade,
			        newThreatLevel.Name(), null);

			AddBackToPhysicalSeclevelsButton(form);
			return true;
		} else if (error.JEquals("corrupt")) {
			//Password file corrupt
			SecurityLevelsToadlet.SendPasswordFileCorruptedPageInner(helper, core.GetNode().GetMasterPasswordFile().GetPath());
			return true;
		} else if (error.JEquals("delete")) {
			SecurityLevelsToadlet.SendCantDeleteMasterKeysFileInner(helper, core.GetNode().GetMasterPasswordFile().GetPath(), newThreatLevel.Name());
			return true;
		}

		//Error type was not recognized.
		return false;
	}

	public virtual SecurityLevels.PHYSICAL_THREAT_LEVEL GetCurrentLevel() {
		return core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel();
	}

	public virtual string PostStep(IHTTPRequest request) {
		string errorCorrupt = FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL+"&error=corrupt";
		string pass = request.GetPartAsStringFailsafe("masterPassword", SecurityLevelsToadlet.MAX_PASSWORD_LENGTH);
		string confirmPass = request.GetPartAsStringFailsafe("confirmMasterPassword", SecurityLevelsToadlet.MAX_PASSWORD_LENGTH);
		bool passwordIsBlank = pass.JIsEmpty() && confirmPass.JIsEmpty();
		bool passwordsDoNotMatch = !pass.JEquals(confirmPass);

		string physicalThreatLevel = request.GetPartAsStringFailsafe("security-levels.physicalThreatLevel", 128);
		SecurityLevels.PHYSICAL_THREAT_LEVEL oldThreatLevel = core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel();
		SecurityLevels.PHYSICAL_THREAT_LEVEL newThreatLevel = SecurityLevels.ParsePhysicalThreatLevel(physicalThreatLevel);
		if (FirstTimeWizardToadlet.ShouldLogMinor()) {
			Logger.Minor(this, "Old threat level: " + oldThreatLevel + " new threat level: " + newThreatLevel);
		}

		/*If the user didn't select a network security level before clicking continue, the selected
		* security level could not be determined, clicked back from a password error page, redirect to the main page.*/
		if (newThreatLevel == null || !request.IsPartSet("security-levels.physicalThreatLevel") ||
		        request.IsPartSet("backToMain")) {
			return FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL.Name();
		}
		//Changing to high physical threat level: set password.
		if (newThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.HIGH && oldThreatLevel != newThreatLevel) {
			if (passwordIsBlank) {
				// Must set the password to something non-blank.
				return PromptPassword(newThreatLevel, PASSWORD_PROMPT.SET_BLANK);
			} else if (passwordsDoNotMatch) {
				//Must Confirm the password before setting it
				return PromptPassword(newThreatLevel, PASSWORD_PROMPT.SET_NO_MATCH);
			} else {
				try {
					if(oldThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.NORMAL ||
					        oldThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.LOW) {
						core.GetNode().ChangeMasterPassword("", pass, true);
					} else {
						core.GetNode().SetMasterPassword(pass, true);
					}
				} catch (Freenet.Node.Node.AlreadySetPasswordException e) {
					// Do nothing, already set a password.
				} catch (MasterKeysWrongPasswordException e) {
					throw new IOException("Incorrect password when changing from another level to high", e);
				} catch (MasterKeysFileSizeException e) {
					return errorCorrupt;
				}
			}
		}
		//Decreasing to low or normal from high: remove password.
		if ((newThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.LOW || newThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.NORMAL) &&
			        oldThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.HIGH) {
			if (passwordIsBlank) {
				//Prompt for the old password, which is needed to decrypt
				return PromptPassword(newThreatLevel, PASSWORD_PROMPT.DECRYPT_BLANK);
			} else if (core.GetNode().GetMasterPasswordFile().JExists()) {
				//Old password for decryption specified.
				try {
					core.GetNode().ChangeMasterPassword(pass, "", true);
				} catch (IOException e) {
					if(!core.GetNode().GetMasterPasswordFile().JExists()) {
						// Ok.
						Console.WriteLine("Master password file no longer exists, assuming this is deliberate");
					} else {
						Console.Error.WriteLine("Cannot change password as cannot write new passwords file: "+e);
						e.PrintStackTrace();
						throw new IOException("cantWriteNewMasterKeysFile", e);
					}
				} catch (MasterKeysWrongPasswordException e) {
					return PromptPassword(newThreatLevel, PASSWORD_PROMPT.DECRYPT_WRONG);
				} catch (MasterKeysFileSizeException e) {
					return errorCorrupt;
				} catch (Freenet.Node.Node.AlreadySetPasswordException e) {
					Console.Error.WriteLine("Already set a password when changing it - maybe master.keys copied in at the wrong moment???");
				}
			}

		}
		//Maximum threat level: remove master keys file.
		if (newThreatLevel == SecurityLevels.PHYSICAL_THREAT_LEVEL.MAXIMUM) {
			try {
				core.GetNode().KillMasterKeysFile();
			} catch (IOException e) {
				return FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL+
				        "&error=delete&newThreatLevel="+newThreatLevel.Name();
			}
		}
		SetThreatLevel(newThreatLevel, oldThreatLevel);
		return FirstTimeWizardToadlet.WIZARD_STEP.NAME_SELECTION.Name();
	}

	/**
	 * Internal utility function for displaying a password prompt.
	 * @param newThreatLevel the user-selected threat level, to be used in creating the form.
	 * @param type what type of prompt needed
	 * @return URL to display the requested page
	 */
	private string PromptPassword(SecurityLevels.PHYSICAL_THREAT_LEVEL newThreatLevel, PASSWORD_PROMPT type) {
		if (type == PASSWORD_PROMPT.DECRYPT_WRONG) {
			Console.Error.WriteLine("Wrong password!");
		}
		StringBuilder destination = new StringBuilder(FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL+
		        "&error=pass&newThreatLevel=").Append(newThreatLevel.Name()).Append("&type=").Append(type.Name());
		return destination.ToString();
	}

	public virtual void SetThreatLevel(SecurityLevels.PHYSICAL_THREAT_LEVEL newThreatLevel, SecurityLevels.PHYSICAL_THREAT_LEVEL oldThreatLevel) {
		core.GetNode().GetSecurityLevels().SetThreatLevel(newThreatLevel);
		core.StoreConfig();
		try {
			core.GetNode().LateSetupDatabase(null);
		} catch (MasterKeysWrongPasswordException e) {
			// Ignore, impossible???
			Console.Error.WriteLine("Failed starting up database while switching physical security level to "+newThreatLevel+" from "+oldThreatLevel+" : wrong password - this is impossible, it should have been handled by the other cases, suggest you remove master.keys");
		} catch (MasterKeysFileSizeException e) {
			Console.Error.WriteLine("Failed starting up database while switching physical security level to "+newThreatLevel+" from "+oldThreatLevel+" : "+core.GetNode().GetMasterPasswordFile()+" is too " + e.SizeToString());
		}
	}

	private void AddBackToPhysicalSeclevelsButton(HTMLNode form) {
		form.AddChild("p").AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "backToMain", WizardL10n.L10n("backToSecurityLevels")});
	}
}
