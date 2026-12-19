import argparse, hashlib, json, pathlib, zipfile

p = argparse.ArgumentParser()
p.add_argument('--app', required=True)
p.add_argument('--output', required=True)
p.add_argument('--patch-root', required=True)
p.add_argument('--bridge', required=True)
p.add_argument('--changed-file')
a = p.parse_args()
app, out, patch, bridge = map(pathlib.Path, (a.app, a.output, a.patch_root, a.bridge))
out.parent.mkdir(parents=True, exist_ok=True)
files = {}
for root in (app, patch):
    for f in root.rglob('*'):
        if f.is_file() and f.suffix.lower() not in ('.pdb',):
            rel = f.relative_to(root)
            target = pathlib.Path('BotPatch') / rel if root == patch else rel
            files[target.as_posix()] = f
files['BotPatch/OasisManager.Bridge.dll'] = bridge
files['LICENSE'] = pathlib.Path('LICENSE')
files['OASISBOT-SOURCE-OFFER.txt'] = pathlib.Path('docs/OASISBOT-SOURCE-OFFER.txt')
files['patches/oasisbot-2.10.1-user-root.patch'] = pathlib.Path('patches/oasisbot-2.10.1-user-root.patch')
files['README.md'] = pathlib.Path('README.md')
files['QUICKSTART-AR.md'] = pathlib.Path('docs/QUICKSTART-AR.md')
files['VERIFICATION.md'] = pathlib.Path('docs/VERIFICATION.md')
if (app / 'coreclr.dll').exists() or (app / 'OasisManager.App.exe.config').exists():
    files['Start-OasisManager.bat'] = pathlib.Path('scripts/Start-OasisManager.bat')
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for name, source in files.items():
        z.write(source, name)
with zipfile.ZipFile(out) as z:
    assert len(z.namelist()) == len(set(z.namelist()))
    assert 'OasisManager.App.exe' in z.namelist()
    if (app / 'OasisManager.App.dll').exists():
        assert 'OasisManager.App.dll' in z.namelist()
        assert 'OasisManager.App.runtimeconfig.json' in z.namelist()
    else:
        assert 'OasisManager.App.exe.config' in z.namelist()
    assert 'BotPatch/RSBot.Core.dll' in z.namelist()
    assert 'BotPatch/Data/Plugins/RSBot.General.dll' in z.namelist()
    assert 'BotPatch/OasisManager.Bridge.dll' in z.namelist()
    assert not any('..' in n or n.startswith('/') for n in z.namelist())
    manifest = [{'path': n, 'sha256': hashlib.sha256(z.read(n)).hexdigest(), 'size': len(z.read(n))} for n in z.namelist()]
    print(json.dumps(manifest, indent=2))
print('PACKAGE VERIFIED:', out, out.stat().st_size)
