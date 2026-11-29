#!/usr/bin/env python3
"""Static checks for WPF XAML that the compiler does not catch:
 - {StaticResource X}/{DynamicResource X} keys exist (app-level or same file, defined before use in dictionaries)
 - Style keys are applied to elements matching their TargetType
 - x:Name uniqueness per file
"""
import re, sys, pathlib
import xml.etree.ElementTree as ET

root = pathlib.Path(sys.argv[1])
files = list(root.rglob('*.xaml'))
NS_X = '{http://schemas.microsoft.com/winfx/2006/xaml}'
problems = []

def local(tag):
    return tag.split('}')[-1]

def keys_in(path):
    tree = ET.parse(path)
    out = {}
    for el in tree.iter():
        k = el.attrib.get(NS_X + 'Key')
        if k:
            out[k] = local(el.tag), el.attrib.get('TargetType')
    return out

app_files = [p for p in files if p.name in ('IslandStyles.xaml', 'App.xaml')]
app_keys = {}
for p in app_files:
    app_keys.update(keys_in(p))

# style target types (app-level)
def style_targets(keys):
    return {k: (v[1] or '').replace('{x:Type ', '').rstrip('}') for k, v in keys.items() if v[0] == 'Style'}

for p in files:
    text = p.read_text(encoding='utf-8')
    tree = ET.parse(p)
    file_keys = keys_in(p)
    all_keys = dict(app_keys); all_keys.update(file_keys)
    targets = style_targets(all_keys)
    # resource refs
    for m in re.finditer(r'\{(StaticResource|DynamicResource)\s+([A-Za-z0-9_.]+)\}', text):
        k = m.group(2)
        if k not in all_keys:
            problems.append(f'{p.name}: missing resource key {k}')
    # order inside dictionaries: a StaticResource must be defined earlier in the same file if not app-level
    if p.name == 'IslandStyles.xaml':
        defined = set()
        for line_no, line in enumerate(text.splitlines(), 1):
            for m in re.finditer(r'\{StaticResource\s+([A-Za-z0-9_.]+)\}', line):
                if m.group(1) not in defined:
                    problems.append(f'{p.name}:{line_no}: {m.group(1)} used before definition')
            for m in re.finditer(r'x:Key="([^"]+)"', line):
                defined.add(m.group(1))
    # style target type checks
    names = {}
    template_names = set()
    for el in tree.iter():
        if local(el.tag) in ('ControlTemplate', 'DataTemplate', 'ItemsPanelTemplate'):
            for sub in el.iter():
                if sub is not el and sub.attrib.get(NS_X + 'Name'):
                    template_names.add(id(sub))
    for el in tree.iter():
        tag = local(el.tag)
        st = el.attrib.get('Style', '')
        m = re.match(r'\{StaticResource\s+([A-Za-z0-9_.]+)\}', st)
        if m and m.group(1) in targets:
            t = targets[m.group(1)]
            if t and t != tag:
                problems.append(f'{p.name}: Style {m.group(1)} (TargetType {t}) applied to <{tag}>')
        n = el.attrib.get(NS_X + 'Name')
        if n and id(el) not in template_names:
            if n in names:
                problems.append(f'{p.name}: duplicate x:Name {n}')
            names[n] = tag
    # BasedOn checks
    for el in tree.iter():
        if local(el.tag) == 'Style' and 'BasedOn' in el.attrib:
            m = re.match(r'\{StaticResource\s+([A-Za-z0-9_.]+)\}', el.attrib['BasedOn'])
            if m:
                base = targets.get(m.group(1))
                t = (el.attrib.get('TargetType') or '').replace('{x:Type ', '').rstrip('}')
                if base and t and base != t:
                    problems.append(f'{p.name}: Style BasedOn {m.group(1)} ({base}) but TargetType {t}')

print('\n'.join(problems) if problems else 'XAML lint OK: %d files' % len(files))
sys.exit(1 if problems else 0)
