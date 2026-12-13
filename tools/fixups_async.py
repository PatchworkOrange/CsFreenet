"""Hand fixes for the translated client-layer files (applied after every regeneration)."""
import re, sys, os
D = sys.argv[1]
def rd(f): return open(os.path.join(D, f)).read()
def wr(f, s): open(os.path.join(D, f), 'w').write(s)
def rep(f, old, new, count=1, regex=False):
    s = rd(f)
    if regex:
        s2 = re.sub(old, new, s, count=0 if count == 0 else count, flags=re.S)
        if s2 == s: print('fixups_async MISSING', f, old[:70])
    else:
        if old not in s: print('fixups_async MISSING', f, old[:70]); return
        s2 = s.replace(old, new) if count == 0 else s.replace(old, new, count)
    wr(f, s2)

# ContainerSizeEstimator (freenet.support) uses the api ManifestElement
rep('ContainerSizeEstimator.cs', r'(?<![\w.])ManifestElement\b', 'Freenet.Support.Api.ManifestElement', 0, regex=True)

# short ternaries
rep('SingleFileInserter.cs', 'short codecID = bestCodec == null ? -1 : bestCodec.metadataID;', 'short codecID = bestCodec == null ? (short)-1 : bestCodec.metadataID;')
rep('SingleFileInserter.cs', 'short codecNumber = bestCodec == null ? -1 : bestCodec.metadataID;', 'short codecNumber = bestCodec == null ? (short)-1 : bestCodec.metadataID;')

# USKManager: no HighLevelSimpleClient yet; build the same fetch contexts directly
rep('USKManager.cs', r'I?HighLevelSimpleClient client = core\.MakeClient\([^;]*\);\s*client\.SetMaxIntermediateLength\([^;]*\);\s*client\.SetMaxLength\([^;]*\);\s*backgroundFetchContext = client\.GetFetchContext\(\);',
    'var clientEvents = new SimpleEventProducer();\n\t\tlong maxLen = Freenet.Clients.Http.FProxyToadlet.MAX_LENGTH_NO_PROGRESS;\n\t\tbackgroundFetchContext = HighLevelSimpleClientImpl.MakeDefaultFetchContext(maxLen, maxLen, core.tempBucketFactory, clientEvents);', regex=True)
rep('USKManager.cs', 'realFetchContext = client.GetFetchContext();', 'realFetchContext = HighLevelSimpleClientImpl.MakeDefaultFetchContext(maxLen, maxLen, core.tempBucketFactory, clientEvents);')
rep('USKManager.cs', 'LRUMap.CreateSafeMap(USK.FAST_COMPARATOR)', 'LRUMap<USK, USKFetcher>.CreateSafeMap(USK.FAST_COMPARATOR)')
rep('USKManager.cs', '''				foreach (KeyValuePair<USK, long> entry in temporaryBackgroundFetchersPrefetch) {''', '''				List<USK> resetCounters = new List<USK>();
				foreach (KeyValuePair<USK, long> entry in temporaryBackgroundFetchersPrefetch) {''')
rep('USKManager.cs', 'entry.SetValue(-1L); // Reset counter until new data comes in', 'resetCounters.Add(entry.Key); // Reset counter until new data comes in')
rep('USKManager.cs', r'(resetCounters\.Add\(entry\.Key\);.*?\n\t\t\t\t\}\n)', r'\1\t\t\t\tforeach (USK k in resetCounters) temporaryBackgroundFetchersPrefetch.JPut(k, -1L);\n', regex=True)

# BaseManifestPutter: Java Map.get(Object)
rep('BaseManifestPutter.cs', 'outer.putHandlersArchiveTransformMap.JGet(archive.selfHandle).JAdd(ph);', 'outer.putHandlersArchiveTransformMap.JGet((ArchivePutHandler)archive.selfHandle).JAdd(ph);')

# SingleFileFetcher keeps Java's ArrayList<COMPRESSOR_TYPE>; pass it as the Compressor list

# java.io.File -> FileInfo in the truncation paths
rep('SplitFileFetcher.cs', 'fileCompleteViaTruncation = FileUtil.CreateTempFile(targetFile.GetName(), ".freenet-tmp", targetFile.GetParentFile());',
    'fileCompleteViaTruncation = new FileInfo(FileUtil.CreateTempFile(targetFile.Name, ".freenet-tmp", targetFile.DirectoryName!));')
rep('ClientGetter.cs', r'RandomAccessFile raf = null;(.*?)raf = new RandomAccessFile\(tempFile, "rw"\);\s*if\(raf\.Length < length\)\s*throw new IOException\("File is shorter than target length "\+length\);\s*raf\.JSetLength\(length\);\s*Stream @is = new BufferedInputStream\(JavaIO\.OpenRead\(raf\.GetFD\(\)\)\);',
    r'FileStream raf = null;\1raf = new FileStream(tempFile.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);\n            if(raf.Length < length)\n                throw new IOException("File is shorter than target length "+length);\n            raf.SetLength(length);\n            Stream @is = new BufferedInputStream(raf);', regex=True)
rep('ClientGetter.cs', 'if(!FileUtil.MoveTo(tempFile, completionFile))', 'if(!FileUtil.MoveTo(tempFile.FullName, completionFile.FullName))')
rep('ClientGetter.cs', 'return ((FileBucket)returnBucket).GetFile();', 'return new FileInfo(((FileBucket)returnBucket).GetFile());')
rep('SplitFileFetcher.cs', 'fileCompleteViaTruncation, context.GetFileRandomAccessBufferFactory(persistent),', 'fileCompleteViaTruncation?.FullName, context.GetFileRandomAccessBufferFactory(persistent),')
rep('SplitFileFetcher.cs', 'new PooledFileRandomAccessBuffer(fileCompleteViaTruncation, false,', 'new PooledFileRandomAccessBuffer(fileCompleteViaTruncation.FullName, false,')
