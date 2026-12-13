#!/bin/bash
# Smoke test of the real node: start the launcher in a fresh directory with an on-disk salted-hash
# store and the web interface, wait for startup, fetch some pages, stop it with SIGTERM, start it again and check it kept its identity.
set -u
L=${L:-/home/claude/FreenetCS/src/Freenet.Launcher/bin/Debug/net10.0/Freenet.Launcher.dll}
D=$(mktemp -d /tmp/fcs-smoke-XXXX); cd $D
PORT=${PORT:-47321}
cat > freenet.ini <<INI
node.listenPort=$PORT
node.storeType=salt-hash
node.storeSize=67108864
node.storePreallocate=false
node.opennet.enabled=false
fproxy.enabled=true
fproxy.port=${HTTP:-18888}
fproxy.bindTo=127.0.0.1
fproxy.allowedHosts=127.0.0.1
fproxy.allowedHostsFullAccess=127.0.0.1
fproxy.hasCompletedWizard=true
fcp.enabled=true
fcp.port=19481
console.enabled=false
pluginmanager.enabled=false
node.updater.enabled=false
logger.priority=ERROR
End
INI
run() {
  dotnet $L > $1 2>&1 & PID=$!
  for i in $(seq 1 180); do grep -q "Node initialization completed\|Failed to load\|Unhandled" $1 && break; sleep 1; done
  grep -q "Node initialization completed" $1 || { echo "FAIL: startup ($1)"; tail -20 $1; kill $PID; exit 1; }
  # the web interface, including the pages that need the real node's logger config
  for p in / /stats/ "/?latestlog" /config/logger /static/reset.css; do
    code=$(curl -s -o /dev/null -w '%{http_code}' --noproxy '*' "http://127.0.0.1:${HTTP:-18888}$p")
    echo "GET $p -> $code"
    [ "$code" = 200 ] || { echo "FAIL: GET $p gave $code"; kill $PID; exit 1; }
  done
  kill -TERM $PID; wait $PID; echo "exit code $?"
}
run first.txt; ID1=$(grep ^identity= node-$PORT)
ls datastore/CHK-store.hd >/dev/null || { echo "FAIL: no datastore"; exit 1; }
run second.txt; ID2=$(grep ^identity= node-$PORT)
grep -q "Creating new cryptographic keys" second.txt && { echo "FAIL: keys recreated"; exit 1; }
[ "$ID1" = "$ID2" ] || { echo "FAIL: identity changed"; exit 1; }
echo "OK: node started twice in $D with the same identity"
