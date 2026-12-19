import argparse, hashlib, json, pathlib, zipfile
p = argparse.ArgumentParser()
p.add_argument('--component', choices=['app', 'bridge'], required=True)
p.add_argument('--app-dir', default='publish/app')
p.add_argument('--output', required=True)
a = p.parse_args()
root = pathlib.Path('.')
out = pathlib.Path(a.output)
if a.component == 'app':
    inputs = [pathlib.Path(a.app_dir)]
else:
    inputs = [pathlib.Path('src/OasisManager.Bridge/bin/Release/net8.0-windows'), pathlib.Path('src/OasisManager.Protocol/bin/Release/net8.0'), pathlib.Path('src/OasisManager.Infrastructure/bin/Release/net8.0')]
files = {}
for directory in inputs:
    for f in directory.rglob('*'):
        if not f.is_file() or f.suffix.lower() == '.pdb': continue
        name = f.relative_to(directory).as_posix()
        if name in ('OasisManager.App.deps.json', 'OasisManager.App.runtimeconfig.json') and a.component == 'bridge': continue
        files[name] = f
if a.component == 'bridge':
    for name in list(files):
        if name == 'OasisManager.App.dll': del files[name]
files['CHANGED-FILES.txt'] = None
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    manifest = []
    for name, f in files.items():
        data = b'' if f is None else f.read_bytes()
        if f is not None: z.writestr(name, data)
        manifest.append({'path': name, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()})
    changed = ''.join(i['path'] + '\n' for i in manifest if i['path'] != 'CHANGED-FILES.txt')
    z.writestr('CHANGED-FILES.txt', changed)
    z.writestr('update-manifest-unsigned.json', json.dumps({'component': a.component, 'files': manifest, 'signed': False}, indent=2))
with zipfile.ZipFile(out) as z:
    assert 'CHANGED-FILES.txt' in z.namelist()
    for n in z.namelist(): assert not n.startswith('/') and '..' not in pathlib.PurePosixPath(n).parts
print('INCREMENTAL ARCHIVE VERIFIED', out, len(files))
