# iter.sh TestClass [method]: build the tests and run one class, printing the first failure's stack.
cd /home/claude/localtest
timeout 900 dotnet build 2>&1 | grep -E " error " | sort -u | cut -c1-240 | head -15
TRACE=1 timeout ${T:-300} dotnet bin/Debug/net10.0/Freenet.Tests.dll "$@" 2>&1 | grep -v "^\[agent\|^- api\|^If a\|^Allowed\|^Use the" | grep -B2 -A12 "^FAIL\|Passed:" | grep -v "System.Reflection\|^   at System.Runtime" | head -40
