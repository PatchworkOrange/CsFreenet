set -e
J=/home/claude/java/fred-next/src/freenet/node
O=/tmp/node
rm -rf $O; mkdir -p $O
export J2CS_USINGS=Freenet.Keys,Freenet.Node,Freenet.Client,Freenet.Client.Events,Freenet.Support.Api,Freenet.Support.IO,Freenet.Support.Mathematics,Freenet.Support.Transport.IP,Freenet.Store,Freenet.Crypt,Freenet.Client.Async,Freenet.IO,Freenet.IO.Comm,Freenet.IO.Xfer,Freenet.Config,Freenet.L10n,Freenet.Node.UserAlerts,Freenet.Node.Stats,Freenet.Node.Probe,Freenet.Client.Filter,Freenet.Store.Caching,Freenet.Pluginmanager,Freenet.Node.Diagnostics,Freenet.Node.Diagnostics.Threads,Freenet.Clients.Http,Freenet.Clients.Fcp,Freenet.Node.Updater,Freenet.Clients.Http.Bookmark,Freenet.Clients.Http.Wizardsteps,Freenet.Support.Compress,Freenet.Crypt.Ciphers,Freenet.Store.SaltedHash,Freenet.Clients.Http.Complexhtmlnodes,Freenet.Support.Transport.IP,Freenet.Store.Caching,Freenet.Clients.Http.Updateableelements,Freenet.Clients.Http.Ajaxpush,Freenet.Clients.Http.Geoip,Freenet.Clients.Http.Utils
S=/home/claude/java/fred-next/src/freenet
python3 /home/claude/tools/j2cs_post.py $O auto $(cd $J; for f in $(cat /home/claude/tools/nodefiles.txt); do echo $J/$f; done) > /dev/null
python3 /home/claude/tools/virt_strip.py $O/*.cs
python3 /home/claude/tools/internalize.py $O/*.cs
VIRT_SKIP=/Node/Translated/ python3 /home/claude/tools/virt.py /home/claude/FreenetCS/src/Freenet $O/*.cs
python3 /home/claude/tools/post_cs.py /home/claude/FreenetCS/src/Freenet $O/*.cs
python3 /home/claude/tools/iface_consts.py $O/*.cs
[ -f /home/claude/tools/fixups_node.py ] && python3 /home/claude/tools/fixups_node.py $O
mkdir -p /home/claude/FreenetCS/src/Freenet/Node/Translated
rm -f /home/claude/FreenetCS/src/Freenet/Node/Translated/*.cs
cp $O/*.cs /home/claude/FreenetCS/src/Freenet/Node/Translated/

python3 /home/claude/tools/unshadow2.py /home/claude/FreenetCS/src/Freenet > /dev/null || true
