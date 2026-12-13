using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * WARNING: this is not as thorough as the HTML filter - we do not
 * enumerate all possible attributes etc. New versions of the spec could
 * conceivably lead to new risks How this would happen: a) Another way to
 * include URLs, apart from @import and url() (we are safe from new @
 * directives though) b) A way to specify the MIME type of includes, IF
 * those includes could be a risky type (HTML, CSS, etc) This is still FAR
 * more rigorous than the old filter though.
 * <p>
 * If you want extra paranoia, turn on paranoidStringCheck, which will
 * throw an exception when it encounters strings with colons in; then the
 * only risk is something that includes, and specifies the type of, HTML,
 * XML or XSL.
 * </p>
 */
class CSSParser : CSSTokenizerFilter {

	internal IFilterCallback cb;
	
	internal CSSParser(
		TextReader r,
		TextWriter w,
		bool paranoidStringCheck,
		IFilterCallback cb,
		string charset,
		bool stopAtDetectedCharset, bool isInline) : base(r, w, cb, charset, stopAtDetectedCharset, isInline) {
		this.cb = cb;
	}

}