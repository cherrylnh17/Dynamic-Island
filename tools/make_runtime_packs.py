# Builds local win-x64 runtime packs (Microsoft.NETCore.App / WindowsDesktop.App .Runtime.win-x64)
# from an installed Windows .NET runtime, so a Linux SDK without NuGet access can publish
# a self-contained single-file exe. Usage: make_runtime_packs.py <WIN_RUNTIME> <DOTNET_ROOT/packs> <version>
import json, os, shutil, sys
from xml.sax.saxutils import quoteattr as q
win_rt, packs, ver = sys.argv[1], sys.argv[2], sys.argv[3]
src_root = f'{win_rt}/shared'
DROP = {'coreclr.dll','clrjit.dll','hostpolicy.dll','hostfxr.dll','System.IO.Compression.Native.dll'}
for fw in ['Microsoft.NETCore.App','Microsoft.WindowsDesktop.App']:
    src = f'{src_root}/{fw}/{ver}'
    pack = f'{packs}/{fw}.Runtime.win-x64/{ver}'
    shutil.rmtree(pack, ignore_errors=True)
    lib = f'{pack}/runtimes/win-x64/lib/net10.0'; nat = f'{pack}/runtimes/win-x64/native'
    os.makedirs(lib); os.makedirs(nat); os.makedirs(f'{pack}/data')
    d = json.load(open(f'{src}/{fw}.deps.json'))
    lib_ent = list(d['targets'].values())[1][f'{fw}.Runtime.win-x64/{ver}']
    rt = lib_ent.get('runtime', {}); nv = lib_ent.get('native', {}); rs = lib_ent.get('resources', {})
    lines = []
    for f, m in rt.items():
        shutil.copy2(f'{src}/{f}', lib)
        lines.append(f'<File Type="Managed" Path={q("runtimes/win-x64/lib/net10.0/"+f)} AssemblyName={q(f[:-4])} AssemblyVersion={q(m["assemblyVersion"])} FileVersion={q(m["fileVersion"])} />')
    natfiles = set(nv)
    # hostfxr lives in host/fxr for the NETCore pack
    if fw == 'Microsoft.NETCore.App':
        shutil.copy2(f'{win_rt}/host/fxr/{ver}/hostfxr.dll', nat); natfiles.add('hostfxr.dll')
    for f in sorted(natfiles):
        if f != 'hostfxr.dll': shutil.copy2(f'{src}/{f}', nat)
        fv = nv.get(f, {}).get('fileVersion', '0.0.0.0')
        drop = ' DropFromSingleFile="true"' if f in DROP else ''
        lines.append(f'<File Type="Native" Path={q("runtimes/win-x64/native/"+f)} FileVersion={q(fv)}{drop} />')
    for f, m in rs.items():
        dst = f'{lib}/{os.path.dirname(f)}'; os.makedirs(dst, exist_ok=True); shutil.copy2(f'{src}/{f}', dst)
        lines.append(f'<File Type="Resources" Path={q("runtimes/win-x64/lib/net10.0/"+f)} Culture={q(m["locale"])} AssemblyName={q(os.path.basename(f)[:-4])} AssemblyVersion="10.0.0.0" FileVersion="0.0.0.0" />')
    xml = f'<FileList Name={q(fw+" "+ver)} TargetFrameworkIdentifier=".NETCoreApp" TargetFrameworkVersion="10.0" FrameworkName={q(fw)}>\n  ' + '\n  '.join(lines) + '\n</FileList>\n'
    open(f'{pack}/data/RuntimeList.xml','w').write(xml)
    # files on disk not covered?
    listed = set(rt)|natfiles|set(rs)
    extra = [f for f in os.listdir(src) if os.path.isfile(f'{src}/{f}') and f not in listed]
    print(fw, len(rt), 'managed', len(natfiles), 'native', len(rs), 'res; unlisted:', extra)
# The SDK also wants the ASP.NET Core runtime pack for self-contained builds (unused here): an empty one is enough.
asp = f'{packs}/Microsoft.AspNetCore.App.Runtime.win-x64/{ver}/data'
os.makedirs(asp, exist_ok=True)
open(f'{asp}/RuntimeList.xml', 'w').write(f'<FileList Name="Microsoft.AspNetCore.App {ver}" TargetFrameworkIdentifier=".NETCoreApp" TargetFrameworkVersion="10.0" FrameworkName="Microsoft.AspNetCore.App"></FileList>\n')
