set -e
J=/home/claude/java/fred-next/src/freenet/client/filter
rm -rf /tmp/j2cs; mkdir -p /tmp/j2cs
python3 /home/claude/tools/j2cs_post.py /tmp/j2cs Freenet.Client.Filter $J/FilterUtils.java $J/ElementInfo.java $J/CSSParser.java $J/CSSReadFilter.java $J/CSSTokenizerFilter.java $J/HTMLFilter.java $J/ContentFilter.java $J/GenericReadFilterCallback.java $J/M3UFilter.java > /dev/null
python3 /home/claude/tools/fixups.py /tmp/j2cs
python3 /home/claude/tools/overrides.py /tmp/j2cs/CSSTokenizerFilter.cs /tmp/j2cs/HTMLFilter.cs
python3 /home/claude/tools/internalize.py /tmp/j2cs/*.cs
[ -f /home/claude/tools/fixups2.py ] && python3 /home/claude/tools/fixups2.py /tmp/j2cs
python3 /home/claude/tools/fixups3.py /tmp/j2cs
cp /tmp/j2cs/*.cs /home/claude/FreenetCS/src/Freenet/Client/Filter/
python3 /home/claude/tools/unshadow2.py /home/claude/FreenetCS/src/Freenet > /dev/null
