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
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * Allows the user to run the content filter on a file and view the result.
 */
public partial class ContentFilterToadlet : Toadlet, ILinkEnabledCallback {
    public const string PATH = "/filterfile/";

    /**
     * What to do the the output from the content filter.
     */
    public partial class ResultHandling : JavaEnum<ResultHandling> {
	public static readonly ResultHandling DISPLAY = new ResultHandling(0, "DISPLAY");
	public static readonly ResultHandling SAVE = new ResultHandling(1, "SAVE");

	internal ResultHandling(int __ordinal, string __name) : base(__ordinal, __name) { }
}

    private readonly NodeClientCore core;

    public ContentFilterToadlet(IHighLevelSimpleClient client, NodeClientCore clientCore) : base(client) {
        this.core = clientCore;
    }

    public override string Path() {
        return PATH;
    }

    public virtual bool IsEnabled (IToadletContext ctx) {
        if(ctx == null) return false;
        bool fullAccess = !container.PublicGatewayMode() || ctx.IsAllowedFullAccess();
        return ctx.IsAdvancedModeEnabled() && fullAccess;
    }

    public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
            {
        if (container.PublicGatewayMode() && !ctx.IsAllowedFullAccess()) {
            SendUnauthorizedPage(ctx);
            return;
        }

        PageMaker pageMaker = ctx.GetPageMaker();

        PageNode page = pageMaker.GetPageNode(L10n("pageTitle"), ctx);
        HTMLNode contentNode = page.GetContentNode();

        contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

        contentNode.AddChild(CreateContent(pageMaker, ctx));

        WriteHTMLReply(ctx, 200, "OK", null, page.Generate());
    }

    public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
            {
        if (container.PublicGatewayMode() && !ctx.IsAllowedFullAccess()) {
            SendUnauthorizedPage(ctx);
            return;
        }
        try {
            // Browse... button on filter page
            if (request.IsPartSet("filter-local")) {
                try {
                    FilterOperation filterOperation = GetFilterOperation(request);
                    ResultHandling resultHandling = GetResultHandling(request);
                    string mimeType = request.GetPartAsStringFailsafe("mime-type", 100);
                    string location = LocalFileFilterToadlet.PATH
                        + "?filter-operation=" + filterOperation
                        + "&result-handling=" + resultHandling
                        + "&mime-type=" + mimeType;
                    MultiValueTable<string, string> responseHeaders = MultiValueTable.From("Location", location);
                    ctx.SendReplyHeaders(302, "Found", responseHeaders, null, 0);
                } catch (BadRequestException e) {
                    string invalidPart = e.GetInvalidRequestPart();
                    if ("filter-operation".JEquals(invalidPart)) {
                        WriteBadRequestError(L10n("errorMustSpecifyFilterOperationTitle"), L10n("errorMustSpecifyFilterOperation"), ctx, true);
                    } else if ("result-handling".JEquals(invalidPart)) {
                        WriteBadRequestError(L10n("errorMustSpecifyResultHandlingTitle"), L10n("errorMustSpecifyResultHandling"), ctx, true);
                    } else {
                        WriteBadRequestError(L10n("errorBadRequestTitle"), L10n("errorBadRequest"), ctx, true);
                    }
                    return;
                }
            // Filter button on local file browser
            } else if (request.IsPartSet(LocalFileBrowserToadlet.selectFile)) {
                HandleFilterRequest(request, ctx, core, true);
            // Filter File button on filter page
            } else if (request.IsPartSet("filter-upload")) {
                HandleFilterRequest(request, ctx, core, false);
            } else {
                HandleMethodGET(uri, new HTTPRequestImpl(uri, "GET"), ctx);
            }
        } finally {
            request.FreeParts();
        }
    }

    private HTMLNode CreateContent(PageMaker pageMaker, IToadletContext ctx) {
        InfoboxNode infobox = pageMaker.GetInfobox(L10n("filterFile"), "filter-file", true);
        HTMLNode filterBox = infobox.GetOuterNode();
        HTMLNode filterContent = infobox.GetContentNode();

        HTMLNode filterForm = ctx.AddFormChild(filterContent, PATH, "filterForm");

        // apply read filter, write filter, or both
        //TODO: radio buttons to select, once ContentFilter supports write filtering
        filterForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "hidden", "filter-operation", FilterOperation.BOTH.ToString() });

        // display in browser or save to disk
        filterForm.AddChild("input",
                new string[] { "type", "name", "value", "id" },
                new string[] { "radio", "result-handling", ResultHandling.DISPLAY.ToString(), "result-handling-display" });
        filterForm.AddChild("label",
                new string[] { "for" },
                new string[] { "result-handling-display" },
                L10n("displayResultLabel"));
        filterForm.AddChild("br");
        filterForm.AddChild("input",
                new string[] { "type", "name", "value", "id" },
                new string[] { "radio", "result-handling", ResultHandling.SAVE.ToString(), "result-handling-save" });
        filterForm.AddChild("label",
                new string[] { "for" },
                new string[] { "result-handling-save" },
                L10n("saveResultLabel"));
        filterForm.AddChild("br");
        filterForm.AddChild("br");

        // mime type
        filterForm.AddChild("#", L10n("mimeTypeLabel") + ": ");
        filterForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "text", "mime-type", "" });
        filterForm.AddChild("br");
        filterForm.AddChild("#", L10n("mimeTypeText"));
        filterForm.AddChild("br");
        filterForm.AddChild("br");

        // file selection
        if (ctx.IsAllowedFullAccess()) {
            filterForm.AddChild("#", L10n("filterFileBrowseLabel") + ": ");
            filterForm.AddChild("input",
                    new string[] { "type", "name", "value" },
                    new string[] { "submit", "filter-local", L10n("filterFileBrowseButton") + "..." });
            filterForm.AddChild("br");
        }
        filterForm.AddChild("#", L10n("filterFileUploadLabel") + ": ");
        filterForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "file", "filename", "" });
        filterForm.AddChild("#", " \u00a0 ");
        filterForm.AddChild("input",
                new string[] { "type", "name", "value" },
                new string[] { "submit", "filter-upload", L10n("filterFileFilterLabel") });
        filterForm.AddChild("#", " \u00a0 ");

        return filterBox;
    }

    private void WriteBadRequestError(string header, string message, IToadletContext context, bool returnToFilterPage)
            {
        PageMaker pageMaker = context.GetPageMaker();
        PageNode page = pageMaker.GetPageNode(header, context);
        HTMLNode contentNode = page.GetContentNode();
        if (context.IsAllowedFullAccess()) {
            contentNode.AddChild(context.GetAlertManager().CreateSummary());
        }
        HTMLNode infoboxContent = pageMaker.GetInfobox("infobox-error", header, contentNode, "filter-error", false);
        infoboxContent.AddChild("#", message);
        if (returnToFilterPage) {
            NodeL10n.GetBase().AddL10nSubstitution(infoboxContent.AddChild("div"),
                    "ContentFilterToadlet.tryAgainFilterFilePage", new string[] { "link" },
                    new HTMLNode[] { HTMLNode.Link(ContentFilterToadlet.PATH) });
        }
        WriteHTMLReply(context, 400, "Bad request", page.Generate());
    }

    /**
     * Handle a request to filter a file.
     */
    private void HandleFilterRequest(IHTTPRequest request, IToadletContext ctx, NodeClientCore core, bool localFile)
            {
        try {
            FilterOperation filterOperation = GetFilterOperation(request);
            ResultHandling resultHandling = GetResultHandling(request);
            string mimeType = request.GetPartAsStringFailsafe("mime-type", 100);
            string filename;
            IBucket bucket;
            if (localFile) {
            	filename = request.GetPartAsStringFailsafe("filename", QueueToadlet.MAX_FILENAME_LENGTH);
	            if (mimeType.JIsEmpty()) {
	                mimeType = DefaultMIMETypes.GuessMIMEType(filename, false);
	            }
	            FileInfo file = new FileInfo(filename);
	            bucket = new FileBucket(file, true, false, false, false);
            } else {
                IHTTPUploadedFile file = request.GetUploadedFile("filename");
                if (file == null) {
                    throw new BadRequestException("filename");
                }
                filename = file.GetFilename();
                if (mimeType.JIsEmpty()) {
                    mimeType = file.GetContentType();
                }
                bucket = file.GetData();
            }
            if (filename.JIsEmpty()) {
                throw new BadRequestException("filename");
            }
            string resultFilename = MakeResultFilename(filename, mimeType);
            try {
                HandleFilter(bucket, mimeType, filterOperation, resultHandling, resultFilename, ctx, core);
            } catch (FileNotFoundException e) {
                WriteBadRequestError(L10n("errorNoFileOrCannotReadTitle"), L10n("errorNoFileOrCannotRead", "file", filename), ctx, true);
            }
        } catch (BadRequestException e) {
            string invalidPart = e.GetInvalidRequestPart();
            if ("filter-operation".JEquals(invalidPart)) {
                WriteBadRequestError(L10n("errorMustSpecifyFilterOperationTitle"), L10n("errorMustSpecifyFilterOperation"), ctx, true);
            } else if ("result-handling".JEquals(invalidPart)) {
                WriteBadRequestError(L10n("errorMustSpecifyResultHandlingTitle"), L10n("errorMustSpecifyResultHandling"), ctx, true);
            } else if ("filename".JEquals(invalidPart)) {
                WriteBadRequestError(L10n("errorNoFileSelectedTitle"), L10n("errorNoFileSelected"), ctx, true);
            } else {
                WriteBadRequestError(L10n("errorBadRequestTitle"), L10n("errorBadRequest"), ctx, true);
            }
        }
    }

    private FilterOperation GetFilterOperation(IHTTPRequest request)
            {
        string s = request.GetPartAsStringFailsafe("filter-operation", 100);
        try {
            return Enum.Parse<FilterOperation>(s);
        } catch (ArgumentException e) {
            throw new BadRequestException("filter-operation", e);
        }
    }

    private ResultHandling GetResultHandling(IHTTPRequest request)
            {
        string s = request.GetPartAsStringFailsafe("result-handling", 100);
        try {
            return ResultHandling.ValueOf(s);
        } catch (ArgumentException e) {
            throw new BadRequestException("result-handling", e);
        }
    }

    private string MakeResultFilename(string originalFilename, string mimeType) {
        string filteredFilename;
        int p = originalFilename.JIndexOf('.', 1);
        if (p > 0) {
            filteredFilename = originalFilename.JSubstring(0, p) + ".filtered" + originalFilename.JSubstring(p);
        } else {
            filteredFilename = originalFilename + ".filtered";
        }
        filteredFilename = FileUtil.Sanitize(filteredFilename, mimeType);
        return filteredFilename;
    }

    private void HandleFilter(IBucket data, string mimeType, FilterOperation operation, ResultHandling resultHandling, string resultFilename, IToadletContext ctx, NodeClientCore core)
            {
        IBucket resultBucket = ctx.GetBucketFactory().MakeBucket(-1);
        string resultMimeType = null;
        bool @unsafe = false;
        try {
            FilterStatus status = ApplyFilter(data, resultBucket, mimeType, operation, core);
            resultMimeType = status.mimeType;
        } catch (UnsafeContentTypeException e) {
            @unsafe = true;
        } catch (IOException e) {
            Logger.Error(this, "IO error running content filter", e);
            throw e;
        }

        if (@unsafe) {
        	SendErrorPage(ctx, 200, L10n("errorUnsafeContentTitle"), L10n("errorUnsafeContent"));
        } else {
            if (resultHandling == ResultHandling.DISPLAY) {
                ctx.SendReplyHeaders(200, "OK", null, resultMimeType, resultBucket.Size());
                ctx.WriteData(resultBucket);
            } else if (resultHandling == ResultHandling.SAVE) {
                MultiValueTable<string, string> headers = new MultiValueTable<string, string>();
                headers.JPut("Content-Disposition", "attachment; filename=\"" + resultFilename + '"');
                headers.JPut("Cache-Control", "private");
                headers.JPut("Content-Transfer-Encoding", "binary");
                ctx.SendReplyHeaders(200, "OK", headers, "application/force-download", resultBucket.Size());
                ctx.WriteData(resultBucket);
            } else {
                throw new BadRequestException("result-handling");
            }
        }
    }

    private FilterStatus ApplyFilter(IBucket input, IBucket output, string mimeType, FilterOperation operation, NodeClientCore core)
            {
        Stream inputStream = null;
        Stream outputStream = null;
        try {
            inputStream = input.GetInputStream();
            outputStream = output.GetOutputStream();
            return ApplyFilter(inputStream, outputStream, mimeType, operation, core);
        } finally {
            Closer.Close(inputStream);
            Closer.Close(outputStream);
        }
    }

    private FilterStatus ApplyFilter(Stream input, Stream output, string mimeType, FilterOperation operation, NodeClientCore core)
            {
        JavaURI fakeUri;
        try {
            fakeUri = new JavaURI("http://127.0.0.1:8888/");
        } catch (URISyntaxException e) {
            Logger.Error(typeof(ContentFilterToadlet), "Inexplicable URI error", e);
            return null;
        }
        //TODO: check operation, once ContentFilter supports write filtering
        return ContentFilter.Filter(input, output, mimeType, fakeUri, null, null, null, null,
                core.GetLinkFilterExceptionProvider());
    }

    internal static string L10n(string key) {
        return NodeL10n.GetBase().GetString("ContentFilterToadlet." + key);
    }

    internal static string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("ContentFilterToadlet." + key, pattern, value);
    }
}
