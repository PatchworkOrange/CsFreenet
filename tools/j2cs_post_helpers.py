import re
def match_brace(s, i):
    """s[i] == '{'; return index of matching '}' (skips strings, chars, comments)."""
    depth = 0; n = len(s); j = i
    while j < n:
        c = s[j]
        if c == '/' and j + 1 < n and s[j+1] == '/':
            j = s.index('\n', j); continue
        if c == '/' and j + 1 < n and s[j+1] == '*':
            j = s.index('*/', j) + 2; continue
        if c == '"':
            j += 1
            while s[j] != '"':
                j += 2 if s[j] == '\\' else 1
            j += 1; continue
        if c == "'":
            j += 1
            while s[j] != "'":
                j += 2 if s[j] == '\\' else 1
            j += 1; continue
        if c == '{': depth += 1
        elif c == '}':
            depth -= 1
            if depth == 0: return j
        j += 1
    raise ValueError('unbalanced')

