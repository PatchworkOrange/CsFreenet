set -e
J=/home/claude/java/fred-next/src/freenet/client/async
O=/tmp/async
rm -rf $O; mkdir -p $O
export J2CS_USINGS=Freenet.Keys,Freenet.Node,Freenet.Client,Freenet.Client.Events,Freenet.Client.Filter,Freenet.Support.Api,Freenet.Support.Compress,Freenet.Store,Freenet.Crypt,Freenet.Client.Async
FILES="ClientGetCallback ManifestElement PersistentStatsPutter SingleFileStreamGenerator PlainManifestPutter USKProxyCompletionCallback SingleKeyListener USKSparseProxyCallback USKFetcherWrapper USKChecker SplitFileFetcherGet SimpleSingleFileFetcher BinaryBlobWriter SimpleHealingQueue ClientGetWorkerThread SplitFileInserterSender BinaryBlobInserter USKFetcherTag USKFetcherTagCallback SplitFileInserter InsertCompressor MultiPutCompletionCallback USKRetriever BaseSingleFileFetcher ContainerInserter DefaultManifestPutter USKInserter SplitFileFetcher ClientPutter USKManager SingleBlockInserter ClientGetter SingleFileInserter SingleFileFetcher BaseManifestPutter USKFetcher"
S=/home/claude/java/fred-next/src/freenet
python3 /home/claude/tools/j2cs_post.py $O auto $(for f in $FILES; do echo $J/$f.java; done) $S/node/SimpleSendableInsert.java $S/support/compress/CompressJob.java $S/support/api/ManifestElement.java $S/support/ContainerSizeEstimator.java $S/node/NullSendableRequestItem.java $S/client/NullClientCallback.java > /dev/null
python3 /home/claude/tools/virt_strip.py $O/*.cs
python3 /home/claude/tools/internalize.py $O/*.cs
VIRT_SKIP=/Client/Async/Translated/ python3 /home/claude/tools/virt.py /home/claude/FreenetCS/src/Freenet $O/*.cs
python3 /home/claude/tools/post_cs.py /home/claude/FreenetCS/src/Freenet $O/*.cs
[ -f /home/claude/tools/fixups_async.py ] && python3 /home/claude/tools/fixups_async.py $O
mkdir -p /home/claude/FreenetCS/src/Freenet/Client/Async/Translated
rm -f /home/claude/FreenetCS/src/Freenet/Client/Async/Translated/*.cs
cp $O/*.cs /home/claude/FreenetCS/src/Freenet/Client/Async/Translated/
python3 /home/claude/tools/unshadow2.py /home/claude/FreenetCS/src/Freenet > /dev/null || true
