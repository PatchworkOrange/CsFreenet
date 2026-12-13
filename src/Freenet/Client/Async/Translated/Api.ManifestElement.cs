using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Support.Api;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Represents an element in a manifest. Fed to *ManifestPutter. An element can be a file or a 
 * redirect.
 */
public class ManifestElement {
    /** Filename */
	internal string name;
	
	/** Full name in the container it is inserted as part of. */
	public readonly string fullName;
	
	/** Data to be inserted. Can be null, if the insert has completed. */
	internal IRandomAccessBucket data;
	
	/** MIME type override. null => use default for filename */
	public readonly string mimeOverride;
	
	/** Original size of the bucket. Can be set explicitly even if data == null. */
	internal long dataSize;
	
	/** Redirect target */
	public readonly FreenetURI targetURI;
	
	/** Construct a ManifestElement for a file. */
	public ManifestElement(string name2, string fullName2, IRandomAccessBucket data2, string mimeOverride2, long size) {
		this.name = name2;
		this.fullName = fullName2;
		this.data = data2;
		// Assert(data != null);
		this.mimeOverride = mimeOverride2;
		this.dataSize = size;
		this.targetURI = null;
	}
	
	public ManifestElement(string name2, IRandomAccessBucket data2, string mimeOverride2, long size2) {
		this.name = name2;
		this.fullName = name2;
		this.data = data2;
		this.mimeOverride = mimeOverride2;
		this.dataSize = size2;
		this.targetURI = null;
	}
	
	/** Copy and change name */
	public ManifestElement(ManifestElement me, string newName) {
		this.name = newName;
		this.fullName = me.fullName;
		this.data = me.data;
		this.mimeOverride = me.mimeOverride;
		this.dataSize = me.dataSize;
		this.targetURI = me.targetURI;
	}
	
	/** Copy and change full name */
	public ManifestElement(ManifestElement me, string newName, string newFullName) {
		this.name = newName;
		this.fullName = newFullName;
		// Assert(fullName != null);
		this.data = me.data;
		this.mimeOverride = me.mimeOverride;
		this.dataSize = me.dataSize;
		this.targetURI = me.targetURI;
	}

	/** Construct a ManifestElement for a redirect */
	public ManifestElement(string name2, FreenetURI targetURI2, string mimeOverride2) {
		this.name = name2;
		this.fullName = name2;
		this.data = null;
		this.mimeOverride = mimeOverride2;
		this.dataSize = -1;
		this.targetURI = targetURI2;
		// Assert(targetURI != null);
	}
	
    public ManifestElement(string name2, string fullName2, string mimeOverride2,
            FreenetURI targetURI2) {
        this.name = name2;
        this.fullName = fullName2;
        this.mimeOverride = mimeOverride2;
        this.targetURI = targetURI2;
        this.data = null;
        this.dataSize = -1;
    }

    public int GetHashCode() {
		return name.GetHashCode();
	}
	
	public virtual bool equals(object o) {
		if(this == o) return true;
		if(o is ManifestElement) {
			if(((ManifestElement)o).name.JEquals(name)) return true;
		}
		return false;
	}

	public virtual void FreeData() {
		if(data != null) {
			data.Free();
		}
	}

	public virtual string GetName() {
		return name;
	}

	public virtual string GetMimeTypeOverride() {
		return mimeOverride;
	}
	/**
	 * A MIME type to feed into ClientMetadata.
	 */
	public virtual string GetMimeType() {
		string mimeType = mimeOverride;
		if((mimeOverride == null) && (name != null))
			mimeType = DefaultMIMETypes.GuessMIMEType(name, true);
		return mimeType;
	}

	public virtual IRandomAccessBucket GetData() {
		return data;
	}
	
	public virtual long GetSize() {
		return dataSize;
	}

	public virtual FreenetURI GetTargetURI() {
		return targetURI;
	}

    public virtual void OnResume(ClientContext context) {
        if(data != null) data.OnResume(context);
    }

}
