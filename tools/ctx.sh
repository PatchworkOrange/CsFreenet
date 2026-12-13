# ctx.sh PATTERN [N]: show source lines of build errors matching PATTERN (from /tmp/nerr.txt)
grep -- "$1" /tmp/nerr.txt | head -${2:-3} | while read l; do f=$(echo "$l" | sed -E 's/\(([0-9]+),.*//'); n=$(echo "$l" | sed -E 's/^[^(]*\(([0-9]+),[0-9]+\).*/\1/'); echo "== $(basename $f):$n: $(sed -n ${n}p $f | sed 's/^\s*//' | cut -c1-220)"; done
