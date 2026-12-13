# Translator tools

Python scripts that converted the large Java files (content filter, client layer) to C#.
They were run on Linux with fixed paths: the fred source at `/home/claude/java/fred-next`,
this repository at `/home/claude/FreenetCS`, the tools at `/home/claude/tools`. Change those
paths (in `j2cs.py`, `inner.py`, `j2cs_post.py`, `virt.py`, `regen*.sh`) to use them elsewhere.

- `regen_async.sh`: regenerates `src/Freenet/Client/Async/Translated/` (client layer).
- `regen.sh`: the content filter batch (older tool versions; not re-run since).
- `j2cs.py` / `j2cs_post.py`: the Java-to-C# translation proper.
- `anon.py`, `inner.py`: anonymous and inner classes (run on the Java source).
- `internalize.py`, `virt.py`, `post_cs.py`, `unshadow2.py`: C#-level passes.
- `fixups*.py`: the hand fixes applied after each regeneration.
- `junit2cs.py`: JUnit 4 tests to xUnit.
