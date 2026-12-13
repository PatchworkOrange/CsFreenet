# Regenerates Node/JavaNameShimsGen.cs (J-name forwarders used by Node/Translated).
cd /home/claude/FreenetCS/src/Freenet
python3 /home/claude/tools/gen_shims.py Node/JavaNameShimsGen.cs Freenet.Node \
 Support/SimpleFieldSet.cs:SimpleFieldSet:JPut=Put,JGet=Get,JIsEmpty=IsEmpty \
 Support/Collections/DoublyLinkedList.cs:DoublyLinkedListImpl:JRemove=Remove,JIsEmpty=IsEmpty \
 IO/Comm/Message.cs:Message:JSet=Set \
 Support/Collections/MiscCollections.cs:SparseBitmap:JAdd=Add,JIsEmpty=IsEmpty,JContains=Contains \
 Support/Collections/MiscCollections.cs:WeakHashSet:JAdd=Add,JRemove=Remove,JContains=Contains,JIsEmpty=IsEmpty \
 Support/Collections/LRU.cs:LRUQueue:JRemove=Remove,JContains=Contains,JGet=Get \
 Support/Collections/LRU.cs:LRUMap:JIsEmpty=IsEmpty \
 Config/Config.cs:SubConfig:JSet=Set \
 Support/SmallSupport.cs:BooleanLastTrueTracker:JSet=Set \
 Store/FreenetStore.cs:CHKStore:JPut=Put \
 Store/FreenetStore.cs:SSKStore:JPut=Put \
 Store/FreenetStore.cs:PubkeyStore:JPut=Put \
 Compat/JavaConcurrent.cs:AtomicIntegerArray:JGet=Get \
 Compat/JavaConcurrent.cs:AtomicBoolean:JSet=Set,JGet=Get \
 Support/Collections/MultiValueTable.cs:MultiValueTable:JPut=Put,JRemove=Remove,JGet=Get,JIsEmpty=IsEmpty,JContainsKey=ContainsKey
