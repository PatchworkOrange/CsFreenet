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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Support.IO;

/** Wraps another LockableRandomAccessBufferFactory to enable encryption if currently turned on. */
public partial class MaybeEncryptedRandomAccessBufferFactory : ILockableRandomAccessBufferFactory {
    
    public MaybeEncryptedRandomAccessBufferFactory(ILockableRandomAccessBufferFactory factory, bool encrypt) {
        this.factory = factory;
        this.reallyEncrypt = encrypt;
    }
    
    private readonly ILockableRandomAccessBufferFactory factory;
    private volatile bool reallyEncrypt;
    private MasterSecret secret;
    
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(MaybeEncryptedRandomAccessBufferFactory));


    public virtual ILockableRandomAccessBuffer MakeRAF(long size) {
        long realSize = size;
        long paddedSize = size;
        MasterSecret secret = null;
        lock (this) {
            if(reallyEncrypt && this.secret != null) {
                secret = this.secret;
                realSize += TempBucketFactory.CRYPT_TYPE.headerLen;
                paddedSize = PaddedEphemerallyEncryptedBucket.PaddedLength(realSize, PaddedEphemerallyEncryptedBucket.MIN_PADDED_SIZE);
                if(logMINOR) Logger.Minor(this, "Encrypting and padding "+size+" to "+paddedSize);
            }
        }
        ILockableRandomAccessBuffer raf = factory.MakeRAF(paddedSize);
        if(secret != null) {
            if(realSize != paddedSize)
                raf = new PaddedRandomAccessBuffer(raf, realSize);
            try {
                raf = new EncryptedRandomAccessBuffer(TempBucketFactory.CRYPT_TYPE, raf, secret, true);
            } catch (GeneralSecurityException e) {
                Logger.Error(this, "Cannot create encrypted tempfile: "+e, e);
            }
        }
        return raf;
    }

    public virtual ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size,
            bool readOnly) {
        bool reallyEncrypt = false;
        lock (this) {
            reallyEncrypt = this.reallyEncrypt;
        }
        if(reallyEncrypt) {
            // FIXME do the encryption in memory? Test it ...
            ILockableRandomAccessBuffer ret = MakeRAF(size);
            ret.Pwrite(0, initialContents, offset, size);
            if(readOnly) ret = new ReadOnlyRandomAccessBuffer(ret);
            return ret;
        } else {
            return factory.MakeRAF(initialContents, offset, size, readOnly);
        }
    }
    
    public virtual void SetMasterSecret(MasterSecret secret) {
        lock (this) {
            this.secret = secret;
        }
    }
    
    public virtual void SetEncryption(bool value) {
        lock (this) {
            reallyEncrypt = value;
        }
        if(factory is PooledFileRandomAccessBufferFactory)
            ((PooledFileRandomAccessBufferFactory)factory).EnableCrypto(value);
    }
    
}
