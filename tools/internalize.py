import re, sys
sys.path.insert(0, '/home/claude/tools')
from j2cs import protect, restore
ACC = re.compile(r'^\s*(public|private|protected|internal|\[|//|/\*|\*|\}|\{|#|case\b|default\b|return\b|using\b|namespace\b|else\b|if\b|for\b|foreach\b|while\b|do\b|switch\b|try\b|catch\b|finally\b|throw\b|break\b|continue\b|goto\b|lock\b)')
DECL = re.compile(r'^(\s*)((?:static|abstract|readonly|override|virtual|sealed|const|volatile|new|partial)\s+)*(class\b|interface\b|enum\b|[\w<>\[\],.?]+\s+\w+\s*(\(|=|;|,)|[A-Z]\w*\s*\()')
def run(p):
    src = open(p).read()
    s, lits = protect(src)
    lines = s.split('\n')
    stack = []
    out = []
    pending_class = False
    paren = 0
    prev = ''
    for line in lines:
        depth_is_class = bool(stack) and stack[-1] == 'c'
        stripped = line.strip()
        cont = prev != '' and not re.search(r'[;{}]\s*$|\*/\s*$|^\s*//|^\s*\[.*\]\s*$|^\s*\*', prev)
        nocomment = re.sub('\x00\\d+\x00', '', stripped).strip()
        if nocomment and not stripped.startswith('//') and not stripped.startswith('*') and not stripped.startswith('/*'):
            prev_next = nocomment
        else:
            prev_next = prev
        if cont: depth_is_class = False
        if not stack and re.match(r'^((?:abstract|sealed|static|partial)\s+)*(class|interface|enum)\s+\w', line):
            line = 'public ' + line
        class_depth = sum(1 for x in stack if x)
        if paren == 0 and depth_is_class and class_depth >= 2 and re.match(r'^\s*(?:\[[^\]]*\]\s*)*private\s+(?!class\b)', line):
            line = re.sub(r'^(\s*(?:\[[^\]]*\]\s*)*)private\s+', r'\1internal ', line)
        if paren == 0 and depth_is_class and stripped and not ACC.match(line) and DECL.match(line):
            m = re.match(r'^(\s*)', line)
            kw = 'public ' if re.search(r'\b(class|interface|enum)\s+\w', line) else 'internal '
            line = m.group(1) + kw + line[len(m.group(1)):]
        _k = re.search(r'\b(class|interface|enum|struct)\s+\w+', line)
        # members of interfaces are public in Java: never make them internal
        is_class_line = ('i' if _k.group(1) == 'interface' else 'c') if _k else False
        for ch in line:
            if ch == '(': paren += 1
            elif ch == ')': paren -= 1
            elif ch == '{':
                stack.append(is_class_line or pending_class)
                is_class_line = False
                pending_class = False
            elif ch == '}':
                if stack: stack.pop()
        if is_class_line and '{' not in line:
            pending_class = is_class_line
        prev = prev_next
        out.append(line)
    open(p, 'w').write(restore('\n'.join(out), lits))
for p in sys.argv[1:]: run(p)
