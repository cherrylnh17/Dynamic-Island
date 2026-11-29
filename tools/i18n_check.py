#!/usr/bin/env python3
"""Checks translations.

Collects every translatable text from the source code:
  C#   : L.T("..."), L.F("...", ...) and L.P("...", count, ...)  (plural: "one|other")
  XAML : {v:T '...'} and <sys:String x:Key="Fmt...">...</sys:String>
and compares the set with each file in src/DynamicIsland/Languages/*.json.

  python tools/i18n_check.py            -> report, exit code 1 if English is missing keys
  python tools/i18n_check.py --keys     -> print all keys (one per line)
  python tools/i18n_check.py --template fr  -> write Languages/fr.json with every key (values = English)

The source language is Indonesian, so id.json may stay empty.
"""
import glob
import html
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
SRC = os.path.join(ROOT, 'src', 'DynamicIsland')
LANG_DIR = os.path.join(SRC, 'Languages')

CS_CALL = re.compile(r'\bL\.(T|F|P)\(\s*"((?:[^"\\]|\\.)*)"')
XAML_T = re.compile(r"\{v:T\s+'((?:[^'\\]|\\.)*)'")
XAML_FMT = re.compile(r'<sys:String x:Key="Fmt[^"]*">([^<]*)</sys:String>')

CS_ESCAPES = {'n': '\n', 't': '\t', 'r': '\r', '"': '"', '\\': '\\', '0': '\0'}


def cs_unescape(s):
    out, i = [], 0
    while i < len(s):
        c = s[i]
        if c == '\\' and i + 1 < len(s):
            n = s[i + 1]
            if n == 'u' and i + 5 < len(s):
                out.append(chr(int(s[i + 2:i + 6], 16)))
                i += 6
                continue
            out.append(CS_ESCAPES.get(n, n))
            i += 2
            continue
        out.append(c)
        i += 1
    return ''.join(out)


def markup_unescape(s):
    # XML entities first (attribute value), then markup-extension backslash escapes.
    s = html.unescape(s)
    return re.sub(r'\\(.)', r'\1', s)


PLURAL_KEYS = set()   # keys used with L.P (may have "one|other" forms)


def collect():
    keys = {}
    for path in glob.glob(os.path.join(SRC, '**', '*.cs'), recursive=True):
        if os.sep + 'obj' + os.sep in path or os.sep + 'bin' + os.sep in path:
            continue
        text = open(path, encoding='utf-8-sig').read()
        for m in CS_CALL.finditer(text):
            key = cs_unescape(m.group(2))
            keys.setdefault(key, os.path.relpath(path, ROOT))
            if m.group(1) == 'P':
                PLURAL_KEYS.add(key)
    for path in glob.glob(os.path.join(SRC, '**', '*.xaml'), recursive=True):
        if os.sep + 'obj' + os.sep in path:
            continue
        text = open(path, encoding='utf-8-sig').read()
        for m in XAML_T.finditer(text):
            keys.setdefault(markup_unescape(m.group(1)), os.path.relpath(path, ROOT))
        for m in XAML_FMT.finditer(text):
            key = html.unescape(m.group(1))
            keys.setdefault(key, os.path.relpath(path, ROOT))
            PLURAL_KEYS.add(key)
    return keys


def placeholders(s):
    return sorted(set(re.findall(r'\{(\d+)(?:[,:][^}]*)?\}', s)))


def main():
    keys = collect()
    if '--keys' in sys.argv:
        for k in sorted(keys):
            print(k)
        return 0
    if '--template' in sys.argv:
        code = sys.argv[sys.argv.index('--template') + 1]
        en = json.load(open(os.path.join(LANG_DIR, 'en.json'), encoding='utf-8'))['strings']
        out = {'language': {'code': code, 'name': code, 'culture': code},
               'strings': {k: en.get(k, k) for k in sorted(keys)}}
        dst = os.path.join(LANG_DIR, code + '.json')
        json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=2)
        print('written', dst)
        return 0

    failed = False
    print(f'{len(keys)} teks yang bisa diterjemahkan')
    for path in sorted(glob.glob(os.path.join(LANG_DIR, '*.json'))):
        code = os.path.splitext(os.path.basename(path))[0]
        data = json.load(open(path, encoding='utf-8'))
        strings = data.get('strings', {})
        missing = [k for k in keys if k not in strings]
        unused = [k for k in strings if k not in keys]
        bad = [k for k, v in strings.items() if k in keys and any(placeholders(k) != placeholders(f) for f in (v.split('|') if '|' not in k else [v]))]
        # "one|other" only works where the code asks for a plural (L.P / Fmt strings)
        wrong_plural = [k for k, v in strings.items() if k in keys and '|' in v and '|' not in k and k not in PLURAL_KEYS]
        print(f'{code}: {len(strings)} terjemahan, {len(missing)} belum, {len(unused)} tidak dipakai, {len(bad)} placeholder salah')
        for k in wrong_plural:
            print(f'   bentuk jamak "|" tapi kode tidak memakai L.P: {k!r}')
            failed = True
        for k in bad:
            print(f'   placeholder berbeda: {k!r} -> {strings[k]!r}')
            failed = True
        if code == 'en':
            for k in sorted(missing):
                print(f'   belum ada: {k!r}  ({keys[k]})')
            failed |= bool(missing)
        for k in sorted(unused):
            print(f'   tidak dipakai: {k!r}')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
