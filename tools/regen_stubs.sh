# Inert stubs for not-yet-converted classes the node code uses (tools/stubs.txt lists the members).
set -e
T=/tmp/stubs_java; O=/tmp/stubs_cs
rm -rf $T $O; mkdir -p $T $O
python3 /home/claude/tools/stubgen.py $T $(cat /home/claude/tools/stubs.txt)
export J2CS_USINGS=${J2CS_USINGS:-Freenet.Keys,Freenet.Node,Freenet.Client,Freenet.Client.Events,Freenet.Support.Api,Freenet.Support.IO,Freenet.Store,Freenet.Crypt,Freenet.Client.Async,Freenet.IO.Comm,Freenet.Config,Freenet.L10n,Freenet.Node.UserAlerts,Freenet.Pluginmanager,Freenet.Clients.Http,Freenet.Clients.Fcp,Freenet.Node.Updater,Freenet.Clients.Http.Bookmark,Freenet.Clients.Http.Wizardsteps}
python3 /home/claude/tools/j2cs_post.py $O auto $T/*.java > /dev/null
python3 /home/claude/tools/internalize.py $O/*.cs
D=/home/claude/FreenetCS/src/Freenet/Node/Stubs
mkdir -p $D; rm -f $D/*.cs; cp $O/*.cs $D/
