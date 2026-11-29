#!/usr/bin/env python3
"""Replace raw invisible / Private-Use-Area characters in C# sources with \\uXXXX escapes."""
import pathlib, sys, unicodedata
root = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else '.')
def needs_escape(c):
    o = ord(c)
    if 0xE000 <= o <= 0xF8FF: return True
    if o == 0x00A0: return True
    return unicodedata.category(c) == 'Cf'
for p in root.rglob('*.cs'):
    if any(part in ('obj', 'bin') for part in p.parts):
        continue
    s = p.read_text(encoding='utf-8-sig')
    t = ''.join('\\u%04X' % ord(c) if needs_escape(c) else c for c in s)
    if t != s:
        p.write_text(t, encoding='utf-8')
        print('normalized', p)
