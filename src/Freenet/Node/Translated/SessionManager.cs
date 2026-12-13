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
using static Freenet.Compat.TimeUnit;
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
 * A basic session manager for cookie-based HTTP session.
 * It allows its parent web interface to associate a "UserID" (a string) with a session ID.  
 * 
 * Formal definition of a SessionManager:
 * A 1:1 mapping of SessionID to UserID. Queries by SessionID and UserID run in O(1).
 * The Session ID primary key consists of: Cookie path + Cookie name + random "actual" session ID
 * The user ID is received from the client application.
 * 
 * Therefore, when multiple client applications want to store sessions, each one is supposed
 * to create its own SessionManager because user IDs might overlap.
 * 
 * The sessions of each application then get their {@link Session} by using a different
 * cookie path OR a different cookie namespace, depending on which constructor you use.
 * 
 * Paths are used when client applications do NOT share the same path on the server.
 * For example "/Chat" would cause the browser to only send back the cookie if the user is
 * browsing "/Chat/", not for "/". 
 * BUT usually we want the menu contents of client applications to be in the logged-in state even if 
 * the user is NOT browsing the client application web interface right now, therefore the "/" path 
 * must be used in most cases.
 * If client application cookies shall be received from all paths on the server, the client
 * application should use the constructor which requires a cookie namespace.
 * 
 * The usage of a namespace gurantees that Sessions of different client applications do not overlap.
 * 
 * @author xor (xor@freenetproject.org)
 */
public partial class SessionManager {

	/**
	 * The amount of milliseconds after which a session is deleted due to expiration.
	 */
	public static readonly long MAX_SESSION_IDLE_TIME = ((long)(1) * 3600000);
	
	public const string SESSION_COOKIE_NAME = "SessionID"; 
	
	private readonly JavaURI mCookiePath;
	private readonly string mCookieNamespace;
	private readonly string mCookieName;

	/**
	 * Constructs a new session manager for use with the given cookie path.
	 * Cookies are only sent back if the user is browsing the domain within that path.
	 * 
	 * @param myCookiePath The path in which the cookies should be valid.
	 */
	public SessionManager(JavaURI myCookiePath) {
		if(myCookiePath.IsAbsolute())
			throw new ArgumentException("Illegal cookie path, must be relative: " + myCookiePath);
		
		if(!myCookiePath.ToString().JStartsWith("/"))
			throw new ArgumentException("Illegal cookie path, must start with /: " + myCookiePath);
		
		// FIXME: The new constructor was written at 2010-11-15. Uncomment the following safety check after we gave plugins some time to migrate
		//	if(myCookiePath.getPath().equals("/"))
		//		throw new IllegalArgumentException("Illegal cookie path '/'. You should use the constructor which allows the specification" +
		//			"of a namespace for using the global path.");
		
		
		// TODO: Add further checks. 
		
		//mCookieDomain = myCookieDomain;
		mCookiePath = myCookiePath;
		mCookieNamespace = "";
		mCookieName = SESSION_COOKIE_NAME;
	}
	
	/**
	 * Constructs a new session manager for use with the "/" cookie path
	 * 
	 * @param myCookieNamespace The name of the client application which uses this cookie. Must not be empty. Must be latin letters and numbers only.
	 */
	public SessionManager(string myCookieNamespace) {
		if(myCookieNamespace.JIsEmpty())
			throw new ArgumentException("You must specify a cookie namespace or use the constructor " +
					"which allows specification of a cookie path.");
		
		if(!StringValidityChecker.IsLatinLettersAndNumbersOnly(myCookieNamespace))
			throw new ArgumentException("The cookie namespace must be latin letters and numbers only.");
		
		//mCookieDomain = myCookieDomain;
		try {
			mCookiePath = new JavaURI("/");
		} catch (URISyntaxException e) {
			throw new Exception(e.Message, e);
		}
		mCookieNamespace = myCookieNamespace;
		mCookieName = myCookieNamespace + SESSION_COOKIE_NAME;
	}
	
	
	public partial class Session {

		internal readonly UUID mID;
		internal readonly string mUserID;
		internal readonly IDictionary<string, object> mAttributes = new JavaHashMap<string, object>();

		internal long mExpiresAtTime;
		
		internal Session(string myUserID, long currentTime) {
			mID = UUID.RandomUUID();
			mUserID = myUserID;
			mExpiresAtTime = currentTime + SessionManager.MAX_SESSION_IDLE_TIME;
		}
		
		public bool Equals(object obj) {
			if(obj == null) return false;
			if(!(obj is Session)) return false;
			Session other = ((Session)obj);
			return other.GetID().JEquals(mID);
		}
		
		public int GetHashCode() {
			return mID.GetHashCode();
		}

		public virtual UUID GetID() {
			return mID;
		}
		
		public virtual string GetUserID() {
			return mUserID;
		}
		
		internal virtual long GetExpirationTime() {
			return mExpiresAtTime;
		}
		
		internal virtual bool IsExpired(long time) {
			return time >= mExpiresAtTime;
		}

		internal virtual void UpdateExpiresAtTime(long currentTime) {
			mExpiresAtTime = currentTime + SessionManager.MAX_SESSION_IDLE_TIME;
		}

		/**
		 * Returns whether this session contains an attribute with the given
		 * name.
		 *
		 * @param name
		 *            The name of the attribute to check for
		 * @return {@code true} if this session contains an attribute with the
		 *         given name, {@code false} otherwise
		 */
		public virtual bool HasAttribute(string name) {
			return mAttributes.ContainsKey(name);
		}

		/**
		 * Returns the value of the attribute with the given name. If there is
		 * no attribute with the given name, {@code null} is returned.
		 *
		 * @param name
		 *            The name of the attribute whose value to get
		 * @return The value of the attribute, or {@code null}
		 */
		public virtual object GetAttribute(string name) {
			return mAttributes.JGet(name);
		}

		/**
		 * Sets the value of the attribute with the given name.
		 *
		 * @param name
		 *            The name of the attribute whose value to set
		 * @param value
		 *            The new value of the attribute
		 */
		public virtual void SetAttribute(string name, object value) {
			mAttributes.JPut(name, value);
		}

		/**
		 * Removes the attribute with the given name. Nothing will happen if
		 * there is no attribute with the given name.
		 *
		 * @param name
		 *            The name of the attribute to remove
		 */
		public virtual void RemoveAttribute(string name) {
			mAttributes.JRemove(name);
		}

		/**
		 * Returns the names of all currently existing attributes.
		 *
		 * @return The names of all attributes
		 */
		public virtual ISet<string> GetAttributeNames() {
			return new HashSet<string>(mAttributes.Keys);
		}

	}

	private readonly LRUMap<UUID, Session> mSessionsByID = new LRUMap<UUID, Session>();
	private readonly Dictionary<string, Session> mSessionsByUserID = new Dictionary<string, Session>();
	
	
	/**
	 * Returns the cookie path as specified in the constructor.
	 * Returns "/" if the constructor which only requires a namespace was used.
	 */
	public virtual JavaURI GetCookiePath() {
		return mCookiePath;
	}
	
	
	/**
	 * Returns the namespace as specified in the constructor.
	 * Returns an empty string if the constructor which requires a cookie path only was used.
	 */
	public virtual string GetCookieNamespace() {
		return mCookieNamespace;
	}
		
	
	/**
	 * Creates a new session for the given user ID.
	 * 
	 * If a session for the given user ID already exists, it is deleted. It is not re-used to ensure that parallel logins with the same user account from 
	 * different computers do not work.
	 *
	 * @param context The ToadletContext in which the session cookie shall be stored.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual Session CreateSession(string userID, IToadletContext context) {
		// We must synchronize around the fetching of the time and mSessionsByID.push() because mSessionsByID is no sorting data structure: It's a plain
		// LRUMap so to ensure that it stays sorted the operation "getTime(); push();" must be atomic.
		long time = Java.CurrentTimeMillis();
		
		RemoveExpiredSessions(time);
		
		DeleteSessionByUserID(userID);
		
		Session session = new Session(userID, time);
		mSessionsByID.Push(session.GetID(), session);
		mSessionsByUserID.JPut(session.GetUserID(), session);
		
		SetSessionCookie(session, context);
		
		return session;
	}
	
	/** 
	 * Returns true if the given {@link ToadletContext} contains a session cookie for a valid (existing and not expired) session.
	 * 
	 * In opposite to {@link getSessionUserID}, this function does NOT extend the validity of the session.
	 * Therefore, this function can be considered as a way of peeking for a session, to decide which Toadlet links should be visible.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool SessionExists(IToadletContext context) {
		UUID sessionID = GetSessionID(context);
		
		if(sessionID == null)
			return false;
		
		RemoveExpiredSessions(Java.CurrentTimeMillis());
		
		return mSessionsByID.ContainsKey(sessionID);
	}
	
	/**
	 * Retrieves the session ID from the session cookie in the given {@link ToadletContext}, checks if it contains a valid (existing and not expired) session
	 * and if yes, returns the {@link Session}. 
	 * 
	 * If the session was valid, then its validity is extended by {@link MAX_SESSION_IDLE_TIME}.
	 * 
	 * If the session did not exist or is not valid anymore, <code>null</code> is returned.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual Session UseSession(IToadletContext context) {
		UUID sessionID = GetSessionID(context);
		if(sessionID == null)
			return null;
		
		// We must synchronize around the fetching of the time and mSessionsByID.push() because mSessionsByID is no sorting data structure: It's a plain
		// LRUMap so to ensure that it stays sorted the operation "getTime(); push();" must be atomic.
		long time = Java.CurrentTimeMillis();
		
		RemoveExpiredSessions(time);
		
		Session session = mSessionsByID.JGet(sessionID);
		
		if(session == null)
			return null;
		
		
		session.UpdateExpiresAtTime(time);
		mSessionsByID.Push(session.GetID(), session);
		
		SetSessionCookie(session, context);
		
		return session;
	}

	/**
	 * Retrieves the session ID from the session cookie in the given {@link ToadletContext}, checks if it contains a valid (existing and not expired) session
	 * and if yes, deletes the session.
	 * 
	 * @return True if the session was deleted, false if there was no session cookie or no session.
	 */
	public virtual bool DeleteSession(IToadletContext context) {
		UUID sessionID = GetSessionID(context);
		if(sessionID == null)
			return false;
		
		return DeleteSession(sessionID);
	}
	
	/**
	 * @return Returns the session ID stored in the cookies of the HTTP headers of the given {@link ToadletContext}. Returns null if there is no session ID stored.
	 */
	private UUID GetSessionID(IToadletContext context) {
		if(context == null)
			return null;
		
		try {
			ReceivedCookie sessionCookie = context.GetCookie(null, mCookiePath, mCookieName);
			
			return sessionCookie == null ? null : UUID.FromString(sessionCookie.GetValue());
		} catch(FormatException e) {
			Logger.Error(this, "Getting session cookie failed", e);
			return null;
		} catch(ArgumentException e) {
			Logger.Error(this, "Getting the value of the session cookie failed", e);
			return null;
		}
	}
	
	/**
	 * Stores a session cookie for the given session in the given {@link ToadletContext}'s HTTP headers.
	 * @param session
	 * @param context
	 */
	private void SetSessionCookie(Session session, IToadletContext context) {
		context.SetCookie(new Cookie(mCookiePath, mCookieName, session.GetID().ToString(), new JavaDate(session.GetExpirationTime())));
	}
	
	/**
	 * Deletes the session with the given ID.
	 * 
	 * @return True if a session with the given ID existed.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool DeleteSession(UUID sessionID) {
		Session session = mSessionsByID.JGet(sessionID);

		if(session == null)
			return false;
		
		mSessionsByID.RemoveKey(sessionID);
		mSessionsByUserID.JRemove(session.GetUserID());
		return true;
	}
	
	/**
	 * Deletes the session associated with the given user ID.
	 * 
	 * @return True if a session with the given ID existed.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool DeleteSessionByUserID(string userID) {
		Session session = mSessionsByUserID.JRemove(userID);
		if(session == null)
			return false;
		
		mSessionsByID.RemoveKey(session.GetID());
		return true;
	}
	
	/**
	 * Garbage-collects any expired sessions. Must be called before client-inteface functions do anything which relies on the existence a session,
	 * that is: creating sessions, using sessions or checking whether sessions exist.
	 * 
	 * FIXME: Before putting the session manager into fred, write a thread which periodically garbage collects old sessions - currently, sessions
	 * will only be garbage collected if any client continues using the SessiomManager
	 * 
	 * @param time The current time.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void RemoveExpiredSessions(long time) {
		for(Session session = mSessionsByID.PeekValue(); session != null && session.IsExpired(time); session = mSessionsByID.PeekValue()) {
			mSessionsByID.PopValue();
			mSessionsByUserID.JRemove(session.GetUserID());
		}
		
		// FIXME: Execute every few hours only.
		VerifySessionsByUserIDTable();
	}
	
	/**
	 * Debug function which checks whether the sessions by user ID table does not contain any sessions which do not exist anymore;
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void VerifySessionsByUserIDTable() {
		
		IEnumeration<Session> sessions = new Freenet.Support.ListEnumeration<Session>(mSessionsByUserID.Values.ToList());
		while(sessions.HasMoreElements()) {
			Session session = sessions.NextElement();
			
			if(!mSessionsByID.ContainsKey(session.GetID())) {
				Logger.Error(this, "Sessions by user ID hashtable contains deleted session, removing it: " + session);
				
				mSessionsByUserID.JRemove(session.GetUserID());
			}
		}
	}

}
