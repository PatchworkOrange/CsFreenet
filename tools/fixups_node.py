"""Hand fixups for the translated freenet.node batch (run by regen_node.sh after post_cs).

Each rule is an exact or regex replacement in one translated file; a rule that no longer
matches prints a warning so drift after translator changes is noticed.
"""
import re, sys, os

D = sys.argv[1]
_cache = {}

def _load(f):
    if f not in _cache:
        _cache[f] = open(os.path.join(D, f)).read()
    return _cache[f]

def sub(f, old, new, count=1, regex=False):
    s = _load(f)
    if regex:
        s2, n = re.subn(old, new, s, count=0 if count == 0 else count, flags=re.S)
    else:
        n = s.count(old)
        s2 = s.replace(old, new) if count == 0 else s.replace(old, new, count)
    if n == 0:
        print('fixups_node: no match in %s for %r' % (f, old[:70]), file=sys.stderr)
    _cache[f] = s2

# --- IUserEvent.Type (nested in an interface; bare 'Type' is System.Type here)

# --- Clone() covariant return: add the interface implementation
sub('HighLevelSimpleClientImpl.cs', '\tpublic virtual HighLevelSimpleClientImpl Clone() {',
    '\tIHighLevelSimpleClient IHighLevelSimpleClient.Clone() => Clone();\n\n\tpublic virtual HighLevelSimpleClientImpl Clone() {')

# --- PeerNode.GetWeakRef: Java returns WeakReference<PeerNode>; the interfaces want their own type
sub('PeerNode.cs', '\tpublic virtual WeakReference<PeerNode> GetWeakRef() {',
    '\tprivate WeakReference<IPeerContext>? weakRefCtx;\n'
    '\tprivate WeakReference<IPeerNodeUnlocked>? weakRefUnlocked;\n'
    '\tWeakReference<IPeerContext> IPeerContext.GetWeakRef() => weakRefCtx ??= new WeakReference<IPeerContext>(this);\n'
    '\tWeakReference<IPeerNodeUnlocked> IPeerNodeUnlocked.GetWeakRef() => weakRefUnlocked ??= new WeakReference<IPeerNodeUnlocked>(this);\n\n'
    '\tpublic virtual WeakReference<PeerNode> GetWeakRef() {')

# --- method named like a nested class (illegal in C#): rename the method
sub('PeerNode.cs', r'(?<![\w.])(?<!new )(?<!internal )OutputLoadTracker\((?!PeerNode outer)', 'GetOutputLoadTracker(', count=0, regex=True)
for _f in sorted(os.listdir(D)):
    if _f.endswith('.cs') and 'OutputLoadTracker(' in _load(_f):
        _cache[_f] = re.sub(r'\.OutputLoadTracker\(', '.GetOutputLoadTracker(', _load(_f))
sub('NodePinger.cs', r'(?<![\w.])(?<!new )CapacityChecker\((?=bool isRealtime, bool isInput\)|isRealtime, isInput\))', 'GetCapacityChecker(', count=0, regex=True)

# --- abstract classes must declare interface members they leave to subclasses
sub('BaseSender.cs', r'(public abstract partial class BaseSender : IByteCounter, IHighHtlAware \{\n)',
    r'\1\tpublic abstract void SentBytes(int x);\n\tpublic abstract void ReceivedBytes(int x);\n\tpublic abstract void SentPayload(int x);\n', regex=True)
for f in ('CHKInsertSender.cs', 'SSKInsertSender.cs', 'RequestSender.cs'):
    for m in ('SentBytes', 'ReceivedBytes', 'SentPayload'):
        sub(f, 'public virtual void %s(int x)' % m, 'public override void %s(int x)' % m)
sub('SecurityLevels.cs', r'(public abstract partial class MyCallback<T> : StringCallback, IEnumerableOptionCallback \{\n)',
    r'\1\tpublic abstract string[] GetPossibleValues();\n', regex=True)
sub('SecurityLevels.cs', 'public virtual string[] GetPossibleValues()', 'public override string[] GetPossibleValues()', count=0)

# --- java.util.Timer / TimerTask
sub('Probe.cs', r'(?<![\w.])Timer(?=\s+timer\b|\(true\)|\s+\w+\) \{)', 'JavaTimer', count=0, regex=True)

# --- 'Probe' alone names the namespace Freenet.Node.Probe inside Freenet.Node
sub('NodeDispatcher.cs', r'(?<![\w.])Probe(?=\s+probe\b)', 'Freenet.Node.Probe.Probe', count=0, regex=True)

# --- raw StoreCallback -> type-erased IStoreCallback / generic method
sub('StoreCallbackStats.cs', 'StoreCallback<object>', 'IStoreCallback', count=0)
sub('NodeStats.cs', 'StoreCallback<object>', 'IStoreCallback', count=0)
sub('Node.cs', r'internal virtual void SetPreallocate\(StoreCallback<object> datastore,\s*bool val\) \{.*?\n\t*\}',
    'internal virtual void SetPreallocate<TB>(StoreCallback<TB> datastore, bool val) where TB : class, IStorableBlock {\n'
    '\t\t\t\t\t\t// Avoid race conditions by checking first.\n'
    '\t\t\t\t\t\tif(datastore.GetStore() is SaltedHashFreenetStore<TB> store)\n'
    '\t\t\t\t\t\t\tstore.SetPreallocate(val);\n\t\t\t\t\t}', regex=True)

# --- ThreadGroup -> ThreadRegistry-backed root group
sub('NodeStats.cs', 'public readonly ThreadGroup rootThreadGroup;', 'public readonly JavaThreadGroup rootThreadGroup;')
sub('NodeStats.cs', r'ThreadGroup tg = Thread\.CurrentThread\.GetThreadGroup\(\);\s*while\(tg\.GetParent\(\) != null\) tg = tg\.GetParent\(\);\s*this\.rootThreadGroup = tg;',
    'this.rootThreadGroup = JavaThreadGroup.Root;', regex=True)
sub('NodeStats.cs', r'public virtual Thread\[\] GetThreads\(\) \{.*?\n\t\}',
    'public virtual IThreadView?[] GetThreads() {\n\t\tint count = 0;\n\t\tIThreadView?[] threads;\n\t\twhile(true) {\n'
    '\t\t\tcount = Math.Max(rootThreadGroup.ActiveCount(), count);\n\t\t\tthreads = new IThreadView?[count*2+50];\n'
    '\t\t\trootThreadGroup.Enumerate(threads);\n\t\t\tif(threads[threads.Length-1] == null) break;\n\t\t}\n\n\t\treturn threads;\n\t}', regex=True)

# --- java.util.Calendar in HourlyStats: compare UTC hours
sub('HourlyStats.cs', 'private Calendar lastHourlyTime;', 'private DateTime lastHourlyTime;')
sub('HourlyStats.cs', 'private Calendar currentTime;', 'private DateTime currentTime;')
sub('HourlyStats.cs', 'lastHourlyTime = Calendar.GetInstance(TimeZone.GetTimeZone("UTC"));', 'lastHourlyTime = DateTime.UtcNow;')
sub('HourlyStats.cs', 'currentTime = Calendar.GetInstance(TimeZone.GetTimeZone("UTC"));', 'currentTime = DateTime.UtcNow;')
sub('HourlyStats.cs', r'JavaDate now = new JavaDate\(\);\s*currentTime\.SetTime\(now\);\s*if \(lastHourlyTime\.JGet\(Calendar\.HOUR_OF_DAY\) !=\s*currentTime\.JGet\(Calendar\.HOUR_OF_DAY\)\) \{(\s*//new hour, cycle things\.\s*)lastHourlyTime\.SetTime\(now\);',
    r'DateTime now = DateTime.UtcNow;\n\t\tcurrentTime = now;\n\t\tif (lastHourlyTime.Hour != currentTime.Hour) {\1lastHourlyTime = now;', regex=True)

# --- java.io.FileFilter anon: a plain predicate class

# --- virt mistakes Items.Remove for an override (no base method)
sub('PeerMessageQueue.cs', 'public override bool Remove(MessageItem item)', 'public virtual bool Remove(MessageItem item)')

sub('PeerNode.cs', 'throw new PeerTooOldException("No ECC support", 1449, gc.GetTime());', 'throw new PeerTooOldException("No ECC support", 1449, gc);')

def remove_block(f, header_regex):
    # delete a member (from its header to its matching closing brace)
    s = _load(f)
    m = re.search(header_regex, s)
    if not m:
        print('fixups_node: no block in %s for %r' % (f, header_regex[:60]), file=sys.stderr)
        return
    i = s.index('{', m.end() - 1)
    d = 0
    for j in range(i, len(s)):
        if s[j] == '{': d += 1
        elif s[j] == '}':
            d -= 1
            if d == 0: break
    _cache[f] = s[:m.start()] + s[j + 1:]

def add_using(f, line):
    s = _load(f)
    last = list(re.finditer(r'(?m)^using [^\n]*\n', s))[-1]
    _cache[f] = s[:last.end()] + line + '\n' + s[last.end():]

sub('DiskSpaceUserAlert.cs', '.GetDir()', '.GetDirFile()', count=0)

sub('Node.cs', 'Freenet.Crypt.Util.mdProviders.Size();', '_ = Freenet.Crypt.Util.mdProviders.Count;')

# Math.Max(0, short) is ambiguous between the short and int overloads
for _f in ('CHKInsertSender.cs', 'RequestSender.cs', 'SSKInsertSender.cs'):
    sub(_f, 'Math.Max((int)0, HopsForFatalTimeoutWaitingForPeer())', 'Math.Max(0, (int)HopsForFatalTimeoutWaitingForPeer())')

# inner/anonymous classes calling outer (or outer's base class) methods
sub('CHKInsertSender.cs', r'(class Runnable_Anon1 : IRunnable \{.*?)int searchTimeout = CalculateTimeout\(htl\);', r'\1int searchTimeout = outer.CalculateTimeout(htl);', regex=True)
sub('LocationManager.cs', 'bool shouldSwap = ShouldSwap(', 'bool shouldSwap = outer.ShouldSwap(', count=0)
sub('MultiMessageCallback.cs', 'if(!Finished()) return;', 'if(!outer.Finished()) return;')

# a local declared after the same-named field is used (legal in Java)
sub('CHKInsertSender.cs', r'(public virtual void OnMatched\(Message m\) \{\s*pn\.SuccessNotOverload\(outer\.realTimeFlag\);\s*)PeerNode pn = (\(PeerNode\) m\.GetSource\(\);.*?)if\(this\.pn\.JEquals\(pn\)\)(.*?)"\+pn\+" != "',
    r'\1PeerNode source = \2if(this.pn.JEquals(source))\3"+source+" != "', regex=True)

# array Clone() returns object
sub('DarknetPeerNode.cs', 'return valuesBackwards.Clone();', 'return JavaArrays.Clone(valuesBackwards);', count=0)

# StoreCallback<? extends StorableBlock> old: one typed local per store kind
sub('Node.cs', 'StoreCallback< IStorableBlock> old;\n', '')
sub('Node.cs', r'lock \(outer\) \{\s*old = outer\.(\w+);\s*outer\.\1 = null;\s*\}\s*outer\.CloseOldStore\(old\);',
    r'{ var __old = outer.\1; lock (outer) { __old = outer.\1; outer.\1 = null; } outer.CloseOldStore(__old); }', count=0, regex=True)

sub('Node.cs', 'SaltedHashFreenetStore.Construct<T>(', 'SaltedHashFreenetStore<T>.Construct(')

# RequestTracker.getTracker returns HashMap<Long, ? extends UIDTag>: use UidMapView
sub('RequestTracker.cs', 'private IDictionary<long, UIDTag> GetTracker(', 'private UidMapView GetTracker(')
sub('RequestTracker.cs', 'return GetOfferTracker(ssk, realTimeFlag);', 'return UidMapView.Of(GetOfferTracker(ssk, realTimeFlag));')
sub('RequestTracker.cs', 'return GetInsertTracker(ssk, local, realTimeFlag);', 'return UidMapView.Of(GetInsertTracker(ssk, local, realTimeFlag));')
sub('RequestTracker.cs', 'return GetRequestTracker(ssk, local, realTimeFlag);', 'return UidMapView.Of(GetRequestTracker(ssk, local, realTimeFlag));')
sub('RequestTracker.cs', 'IDictionary<long, UIDTag> map = GetTracker(', 'UidMapView map = GetTracker(', count=0)
sub('RequestTracker.cs', 'IDictionary<long, UIDTag> mapLock = map;', 'UidMapView mapLock = map;', count=0)
sub('RequestTracker.cs', 'lock (mapLock) {', 'lock (mapLock.Lock) {', count=0)

# Java compound assignments narrow implicitly
sub('LocationManager.cs', 'sleepTime *= nextRandom;', 'sleepTime = (long)(sleepTime * nextRandom);')
sub('RequestSender.cs', 'timeLeft -= timeSinceSent;', 'timeLeft = (int)(timeLeft - timeSinceSent);')
sub('NodeStats.cs', 'result = -1;', 'result = unchecked((byte)-1);')

# entrySet() of a map
sub('LocationManager.cs', 'ISet<KeyValuePair<long, RecentlyForwardedItem>> entrySet = recentlyForwardedIDs;', 'IEnumerable<KeyValuePair<long, RecentlyForwardedItem>> entrySet = recentlyForwardedIDs.ToList();')

# fields named length (the translator maps .length to arrays' .Length)
sub('NPFPacket.cs', 'packet.Length = offset;', 'packet.length = offset;')
sub('NPFPacket.cs', 'length += frag.Length;', 'length += frag.Length();')

# a method named like the enum it returns
for _f in ('OpennetPeerNode.cs', 'OpennetManager.cs'):
    sub(_f, r'(?<![\w.])LinkLengthClass\(\)', 'GetLinkLengthClass()', count=0, regex=True)
    sub(_f, r'\.LinkLengthClass\(\)', '.GetLinkLengthClass()', count=0, regex=True)

sub('Node.cs', 'SaltedHashFreenetStore<T>.Construct(GetStoreDir(),', 'SaltedHashFreenetStore<T>.Construct(GetStoreDir().FullName,')
sub('NodeDispatcher.cs', 'new Probe(node)', 'new Freenet.Node.Probe.Probe(node)')
sub('PeerNode.cs', r'(\*/ )void (ReportFatalTimeoutInWait|ReportAllocated)\(', r'\1internal virtual void \2(', count=0, regex=True)
sub('PeerNode.cs', 'foreach (SlotWaiter w in slots.Values)', 'foreach (SlotWaiter w in slots.Values())')

sub('NodeThreadSnapshot.cs', 'return new List<>(threads);', 'return new List<NodeThreadInfo>(threads);')

sub('PeerMessageQueue.cs', 'list = prev.GetNext();', 'list = (Items)prev.GetNext();')

# --- loopback hooks (Node/NodeLoopback.cs): the minimal node answers from NodeClientCore.loopback
sub('Node.cs', 'public readonly NodeClientCore clientCore;', 'public NodeClientCore clientCore;')
sub('NodeClientCore.cs', r'(public virtual void AsyncGet\(Key key, bool offersOnly, IRequestCompletionListener listener, [^)]*\) \{)',
    r'\1\n\t\tif(loopback != null) { LoopbackAsyncGet(key, listener, realTimeFlag); return; } // loopback', regex=True)
sub('NodeClientCore.cs', r'(public virtual void RealPut\(IKeyBlock block, [^)]*\) \{)',
    r'\1\n\t\tif(loopback != null) { loopback.Put(block); return; } // loopback', regex=True)
sub('NodeClientCore.cs', r'(public virtual long CheckRecentlyFailed\(Key key, bool realTime\) \{)',
    r'\1\n\t\tif(loopback != null) return 0; // loopback', regex=True)
sub('Node.cs', r'(public virtual IKeyBlock Fetch\(Key key, [^)]*\) \{)',
    r'\1\n\t\tif(clientCore?.loopback != null) return clientCore.loopback.Get(key); // loopback', regex=True)
sub('Node.cs', r'(public virtual void Store\(IKeyBlock block, bool deep, [^)]*\) \{)',
    r'\1\n\t\tif(clientCore?.loopback != null) return; // loopback', regex=True)
sub('Node.cs', r'(public virtual long GetUptime\(\) \{)',
    r'\1\n\t\tif(usm == null) return Java.CurrentTimeMillis() - startupTime; // minimal node', regex=True)

sub('NodeClientCore.cs', 'new FilenameGenerator(random, true, GetTempDir(), "temp-")', 'new FilenameGenerator(random, true, GetTempDir().FullName, "temp-")')

# There is no Java service wrapper: running without one is normal, not an error.
sub('Node.cs', r'(\} else \{\s*)Logger\.Error\(this, "NOT using wrapper[^\n]*\n\s*Console\.WriteLine\("NOT using wrapper[^\n]*\n',
    r'\1// (no Java wrapper here: nothing to warn about)\n', regex=True)

# a method named like its class (Java allows it, C# does not)
sub('GetFailedMessage.cs', r'(?<!protected internal )(?<!new )(?<![\w.])GetFailedMessage\(\)', 'GetFailedMessageText()', count=0, regex=True)

# abstract class implementing an interface without declaring all its members
sub('FCPPluginConnectionImpl.cs', r'(public abstract partial class DefaultSendDirectionAdapter : IFCPPluginConnection \{\n)', r'\1        public abstract UUID GetID();\n', regex=True)
sub('FCPPluginConnectionImpl.cs', r'(class Send(?:ToClient|ToServer)Adapter : DefaultSendDirectionAdapter \{.*?)public virtual UUID GetID\(\)', r'\1public override UUID GetID()', count=0, regex=True)

# Anonymous classes nested in anonymous classes: the inner one reads the enclosing anonymous
# object's fields and methods (anon2 lowers innermost first, so it only knows the named class).
for _inner, _encl, _call in (('TransientListJob_Anon1', 'TransientListJob_Anon2', 'FinishComplete(context);'),
                             ('PersistentListJob_Anon2', 'TransientListJob_Anon2', None),
                             ('PersistentListJob_Anon1', 'PersistentListJob_Anon2', 'FinishFinal();')):
    sub('ListPersistentRequestsMessage.cs',
        r'internal %s\(ListPersistentRequestsMessage outer, (?P<ctx>ClientContext context, )?PersistentRequestClient (?P<cg>\w+)(?P<rest>(?:, [\w.]+ \w+)*)\) : base\((?P=cg), outputHandler, context, listRequestIdentifier\) \{ this\.outer = outer;' % _inner,
        r'internal %s __enclosing;\n\t\tinternal %s(ListPersistentRequestsMessage outer, \g<ctx>PersistentRequestClient \g<cg>\g<rest>, %s __enclosing) : base(\g<cg>, __enclosing.outputHandler, context, __enclosing.listRequestIdentifier) { this.outer = outer; this.__enclosing = __enclosing;' % (_encl, _inner, _encl), regex=True)
    if _call:
        sub('ListPersistentRequestsMessage.cs', r'(class %s : \w+ \{.*?)(?<![\w.])%s' % (_inner, re.escape(_call)), r'\1__enclosing.%s' % _call, regex=True)
    sub('ListPersistentRequestsMessage.cs', r'new %s\(outer((?:, \w+)+)\)' % _inner, r'new %s(outer\1, this)' % _inner, regex=True)

# Java Boolean (nullable) fields and parameters of the FCP plugin messages
for _f in ('FCPPluginMessage.cs', 'FCPPluginClientMessage.cs', 'FCPPluginServerMessage.cs'):
    sub(_f, r'\bbool success\b', 'bool? success', count=0, regex=True)
sub('FCPPluginServerMessage.cs', 'sfs.JPut("Success", success);', 'sfs.JPut("Success", success.Value);')
sub('FCPPluginServerMessage.cs', 'if(!success && errorCode != null) {', 'if(!success.Value && errorCode != null) {')

# Java narrowing in compound assignment / byte signedness
sub('MultipleDataCarryingMessage.cs', 'dataLength += bucket.Size();', 'dataLength += (int)bucket.Size();', count=0)
sub('ProbeRequest.cs', 'Probe.MAX_HTL : fs.GetByte(HTL);', 'Probe.MAX_HTL : (byte)fs.GetByte(HTL);')
sub('ProbeError.cs', 'if (code != null) fs.JPut(CODE, code);', 'if (code != null) fs.JPut(CODE, code.Value);')

# UserAlertManager.getAtom builds XML with the JDK's DOM/Transformer: replaced by
# Node/UserAlerts/UserAlertManagerAtom.cs (System.Xml.Linq), same document.
remove_block('UserAlertManager.cs', r'public virtual string GetAtom\(string startURI\) \{')
remove_block('UserAlertManager.cs', r'public partial interface IElementBuilder \{')
remove_block('UserAlertManager.cs', r'public partial class XmlBuilder : IElementBuilder \{')
remove_block('UserAlertManager.cs', r'private string FormatTime\(long time\) \{')

# ToadletContextImpl dispatches HandleMethodXXX by Java reflection and reads @AllowData:
# the same with .NET reflection and AllowDataAttribute.
sub('ToadletContextImpl.cs', r'private static readonly Class<object> HANDLE_PARAMETERS\[\] = new Class<object>\[\] \{[^}]*\};',
    'private static readonly Type[] HANDLE_PARAMETERS = { typeof(JavaURI), typeof(IHTTPRequest), typeof(IToadletContext) };', regex=True)
sub('ToadletContextImpl.cs', r'try \{\s*Class< Toadlet> c = t\.GetType\(\);\s*Method m = c\.GetMethod\(methodName, HANDLE_PARAMETERS\);.*?catch \(InvocationTargetException ite\) \{\s*throw ite\.GetCause\(\);\s*\}',
    '''System.Reflection.MethodInfo m = t.GetType().GetMethod(methodName, HANDLE_PARAMETERS)
			?? throw new MissingMethodException(t.GetType().FullName, methodName);
		if (methodIsConfigurable) {
			var anno = (Freenet.Clients.Http.Annotation.AllowDataAttribute)Attribute.GetCustomAttribute(m, typeof(Freenet.Clients.Http.Annotation.AllowDataAttribute));
			if (anno == null) {
				if (data != null) {
					SendError(sock.GetOutputStream(), 400, "Bad Request", "Content not allowed", true, null);
					ctx.Close();
					return;
				}
			} else if (anno.Value()) {
				if (data == null) {
					SendError(sock.GetOutputStream(), 400, "Bad Request", "Missing Content", true, null);
					ctx.Close();
					return;
				}
			}
		}
		ctx.SetActiveToadlet(t);
		try {
			m.Invoke(t, new object[] {uri, req, ctx});
		} catch (System.Reflection.TargetInvocationException ite) when (ite.InnerException != null) {
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ite.InnerException).Throw();
		}''', regex=True)

# HTTP dates: SimpleDateFormat with Locale.US in UTC
sub('ToadletContextImpl.cs', r'JavaDateFormat sdf = new JavaDateFormat\("EEE, dd MMM yyyy HH:mm:ss \'GMT\'",Locale\.US\);\s*sdf\.SetTimeZone\(TZ_UTC\);\s*return sdf\.Parse\(httpDate\);',
    'var sdf = new JavaDateFormat("EEE, dd MMM yyyy HH:mm:ss \'GMT\'", System.Globalization.CultureInfo.GetCultureInfo("en-US")) { TimeZone = TimeZoneInfo.Utc };\n\t\treturn new JavaDate(sdf.ParseMillis(httpDate));', regex=True)

# nested types of implemented interfaces are not in scope in C#
for _f in sorted(os.listdir(D)):
    if _f.endswith('.cs') and _f != 'FCPPluginConnection.cs' and re.search(r'(?<![\w.])SendDirection\b', _load(_f)) and 'using SendDirection =' not in _load(_f):
        add_using(_f, 'using SendDirection = Freenet.Clients.Fcp.IFCPPluginConnection.SendDirection;')
for _f in sorted(os.listdir(D)):
    if _f.endswith('.cs') and re.search(r':[^{;]*\b(?:AbstractUserEvent|StoringUserEvent(?:<\w+>)?|IUserEvent)\b', _load(_f)):
        add_using(_f, 'using Type = Freenet.Node.UserAlerts.IUserEvent.Type;')
add_using('IncomingPacketFilterImpl.cs', 'using DECODED = Freenet.IO.Comm.IIncomingPacketFilter.DECODED;')

# SimpleFieldSet.KeyIterator is the hand class KeyIteratorImpl (KeyIterator is the method name)
sub('TranslationToadlet.cs', 'using KeyIterator = Freenet.Support.SimpleFieldSet.KeyIterator;', 'using KeyIterator = Freenet.Support.SimpleFieldSet.KeyIteratorImpl;')

# --- web interface (clients/http) ---
# java.lang.Thread fields and runnables
sub('SimpleToadletServer.cs', 'private Thread myThread;', 'private JavaThread myThread;')
sub('SimpleToadletServer.cs', 'new Thread(outer, "SimpleToadletServer")', 'new JavaThread(outer, "SimpleToadletServer")')
sub('SimpleToadletServer.cs', 'new Thread(this, "SimpleToadletServer")', 'new JavaThread(this, "SimpleToadletServer")')
sub('SimpleToadletServer.cs', 'new Thread(this).Start();', 'new JavaThread(this).Start();')
# java.util.Timer
sub('TesterElement.cs', r'internal Timer(\s+)t;', r'internal JavaTimer\1t;', regex=True)
sub('TesterElement.cs', 't = new Timer(true);', 't = new JavaTimer(true);')
sub('ToadletContextImpl.cs', 'internal static TimeZone TZ_UTC = TimeZone.GetTimeZone("UTC");', 'internal static TimeZoneInfo TZ_UTC = TimeZoneInfo.Utc;')
# Exception(Throwable cause): the message is cause.toString()
sub('BadRequestException.cs', 'Exception cause) : base(cause) {', 'Exception cause) : base(cause?.ToString(), cause) {')
sub('ReceivedCookie.cs', 'throw new ArgumentException(e);', 'throw new ArgumentException(e.ToString(), e);', count=0)
# Java keySet() is a Set
sub('LocalFileN2NMToadlet.cs', 'ISet<string> keys = set.Keys;', 'ISet<string> keys = new HashSet<string>(set.Keys);')
sub('SessionManager.cs', 'return mAttributes.Keys;', 'return new HashSet<string>(mAttributes.Keys);')
# the class Bookmark is hidden by the namespace Freenet.Clients.Http.Bookmark
sub('BookmarkEditorToadlet.cs', r'(?m)^(\s*)Bookmark (\w+)', r'\1Freenet.Clients.Http.Bookmark.Bookmark \2', regex=True, count=0)
# raw ConfigCallback<?>
sub('ConfigToadlet.cs', 'ConfigCallback<object> callback = o.GetCallback();', 'ConfigCallbackBase callback = o.GetCallback();')
# inner classes extending inner classes of the outer's base class pass the outer instance on
sub('DarknetConnectionsToadlet.cs', ': base(sortBy, reversed) {', ': base(outer, sortBy, reversed) {')
sub('OpennetConnectionsToadlet.cs', ': base(sortBy, reversed) {', ': base(outer, sortBy, reversed) {')
sub('OpennetConnectionsToadlet.cs', 'internal SimpleColumn_Anon1(OpennetConnectionsToadlet outer) : base() {', 'internal SimpleColumn_Anon1(OpennetConnectionsToadlet outer) : base(outer) {')
# Comparator.comparing(f).reversed()
sub('DiagnosticToadlet.cs', 'threads.JSort(Comparator.Comparing((__p => __p.GetCpuTime())).Reversed());',
    'threads.JSort(Comparer<NodeThreadInfo>.Create((a, b) => b.GetCpuTime().CompareTo(a.GetCpuTime())));')
# NodeStats.getThreads() returns thread views
sub('StatisticsToadlet.cs', 'Thread[] threads = stats.GetThreads();', 'IThreadView[] threads = stats.GetThreads();')
sub('StatisticsToadlet.cs', 'foreach (Thread thread in threads) {', 'foreach (IThreadView thread in threads) {')
# Class.getMethods(): the handleMethodXXX methods
sub('Toadlet.cs', 'Method[] methlist= this.GetType().GetMethods();', 'System.Reflection.MethodInfo[] methlist = this.GetType().GetMethods();')
sub('Toadlet.cs', 'foreach (Method m in methlist) {\n\t\t\t\tstring name = m.GetName();', 'foreach (System.Reflection.MethodInfo m in methlist) {\n\t\t\t\tstring name = m.Name;')
sub('Toadlet.cs', 'HANDLE_METHOD_PREFIX = "handleMethod";', 'HANDLE_METHOD_PREFIX = "HandleMethod";')

sub('BookmarkManager.cs', 'usk.JEquals(', 'usk.Equals(', count=0)
sub('ConnectionsToadlet.cs', '.DirectKeys().JContains(', '.DirectKeys().Contains(')
sub('FProxyFetchTracker.cs', 'fetchers.Values.Stream()', 'fetchers.Values().Stream()')
sub('QueueToadlet.cs', 'new MultiValueTable<>()', 'new MultiValueTable<string, string>()', count=0)
sub('ReceivedCookie.cs', r'\n\s*p\.SetStackTrace\(e\.GetStackTrace\(\)\);', '', regex=True)
sub('SessionManager.cs', 'mSessionsByUserID.Elements()', 'new Freenet.Support.ListEnumeration<Session>(mSessionsByUserID.Values.ToList())')
sub('FCPServer.cs', 'public virtual void makePersistentGlobalRequestBlocking(', 'public virtual void MakePersistentGlobalRequestBlocking(')
# LinkedHashMap.removeEldestEntry: trim after each put
sub('IPConverter.cs', 'return Size() > outer.MAX_ENTRIES;', 'return Count > outer.MAX_ENTRIES;')
sub('IPConverter.cs', 'cache.JPut((int)longip, country);', 'cache.JPut((int)longip, country);\n\t\tvar lru = (LinkedHashMap_Anon1)cache;\n\t\twhile (lru.Count > 0 && lru.RemoveEldestEntry(lru.GetAt(0))) lru.RemoveAt(0);')

# resources come from the assembly (Java: the jar), whose mtime is the resources' mtime
sub('StaticToadlet.cs', 'if (url.GetProtocol().JEquals("jar")) {', 'if (url.GetProtocol().JEquals("resource")) {\n\t\t\treturn new JavaDate(JavaResources.ResourcesMTimeMillis());\n\t\t} else if (url.GetProtocol().JEquals("jar")) {')

# Java toString() always overrides Object.toString (virt.py misses a few nested classes)
for _f in sorted(os.listdir(D)):
    if _f.endswith('.cs') and re.search(r'public (?:virtual )?string ToString\(\)\s*\{', _load(_f)):
        _cache[_f] = re.sub(r'public (?:virtual )?string ToString\(\)(\s*\{)', r'public override string ToString()\1', _load(_f))

for f, s in _cache.items():
    open(os.path.join(D, f), 'w').write(s)
