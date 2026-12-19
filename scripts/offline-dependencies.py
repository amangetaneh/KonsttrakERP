#!/usr/bin/env python3
"""Stage public locked packages; replay with empty user caches (network isolation is external)."""
import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
import hashlib
import gzip
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import ssl
import sys
import urllib.request
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parent.parent
CA_BUNDLE = None
LOCKS = ['ERP/packages.lock.json', 'tests/ERP.Tests/packages.lock.json',
         'ERP/client/package-lock.json',
         '.config/dotnet-tools.json', 'global.json', '.nvmrc']


def digest(data):
    return hashlib.sha256(data).hexdigest()


def verify_integrity(data, integrity):
    algorithm, encoded = integrity.split('-', 1)
    if algorithm not in ('sha512', 'sha256') or base64.b64encode(hashlib.new(algorithm, data).digest()).decode() != encoded:
        raise ValueError('Package integrity mismatch')


def public_download(url):
    if not url.startswith(('https://registry.npmjs.org/', 'https://api.nuget.org/v3-flatcontainer/',
                           'https://api.nuget.org/v3/registration5-gz-semver2/',
                           'https://api.nuget.org/v3/catalog0/')):
        raise ValueError('Only public npm/NuGet inputs are permitted')
    with urllib.request.urlopen(url, timeout=60, context=ssl.create_default_context(cafile=CA_BUNDLE)) as response:
        return response.read()


def public_json(url):
    data = public_download(url)
    if data.startswith(b'\x1f\x8b'):
        data = gzip.decompress(data)
    return json.loads(data)


def new_directory(path):
    path = path.absolute()
    if path.exists() or path.is_symlink() or path == ROOT or ROOT in path.parents:
        raise ValueError('Choose a new directory outside the repository')
    path.mkdir(parents=True, mode=0o700)
    return path


def prepare(output, cache, npm_cache=None):
    output = new_directory(output)
    (output / 'nuget').mkdir()
    (output / 'npm').mkdir()
    records = []
    packages = {}
    for lock in LOCKS[:2]:
        for dependencies in json.loads((ROOT / lock).read_text())['dependencies'].values():
            for name, entry in dependencies.items():
                if 'contentHash' in entry:
                    packages[(name.lower(), entry['resolved'])] = 'sha512-' + entry['contentHash']
    tool = json.loads((ROOT / LOCKS[3]).read_text())['tools']['dotnet-ef']['version']
    for (name, version), integrity in sorted(packages.items()):
        if not re.fullmatch(r'[a-z0-9_.-]+', name + version):
            raise ValueError('Unsafe package name/version')
        data = (cache / name / version / f'{name}.{version}.nupkg').read_bytes()
        folder = cache / name / version
        if json.loads((folder / '.nupkg.metadata').read_text())['contentHash'] != integrity.removeprefix('sha512-'):
            raise ValueError('NuGet cached content hash differs from lock')
        content_hash = integrity
        integrity = 'sha512-' + (folder / f'{name}.{version}.nupkg.sha512').read_text().strip()
        verify_integrity(data, integrity)
        target = f'nuget/{name}.{version}.nupkg'
        (output / target).write_bytes(data)
        records.append({'file': target, 'sha256': digest(data), 'integrity': integrity, 'nugetContentHash': content_hash})
    # EF tool is not covered by project lockfiles: verify against public feed hash.
    url = f'https://api.nuget.org/v3-flatcontainer/dotnet-ef/{tool}/dotnet-ef.{tool}.nupkg'
    data = public_download(url)
    registration = public_json(f'https://api.nuget.org/v3/registration5-gz-semver2/dotnet-ef/{tool}.json')
    catalog = public_json(registration['catalogEntry'])
    if catalog['packageHashAlgorithm'] != 'SHA512':
        raise ValueError('Unsupported public EF archive hash')
    integrity = 'sha512-' + catalog['packageHash']
    verify_integrity(data, integrity)
    target = f'nuget/dotnet-ef.{tool}.nupkg'
    (output / target).write_bytes(data)
    records.append({'file': target, 'sha256': digest(data), 'integrity': integrity, 'url': url})
    npm = json.loads((ROOT / LOCKS[2]).read_text())['packages']
    unique = {entry['resolved']: entry['integrity'] for name, entry in npm.items() if name}

    def fetch(item):
        url, integrity = item
        cached = None
        algorithm, encoded = integrity.split('-', 1)
        if npm_cache and algorithm == 'sha512':
            key = base64.b64decode(encoded).hex()
            cached = npm_cache / '_cacache/content-v2/sha512' / key[:2] / key[2:4] / key[4:]
        data = cached.read_bytes() if cached and cached.is_file() else public_download(url)
        verify_integrity(data, integrity)
        target = 'npm/' + digest(url.encode()) + '.tgz'
        (output / target).write_bytes(data)
        return {'file': target, 'sha256': digest(data), 'integrity': integrity, 'url': url}

    with ThreadPoolExecutor(max_workers=8) as pool:
        records.extend(pool.map(fetch, sorted(unique.items())))
    manifest = {'schemaVersion': 1, 'scope': 'packages only; NOT Linux/browser/system closure or policy approval',
                'locks': {name: digest((ROOT / name).read_bytes()) for name in LOCKS}, 'files': records}
    (output / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
    print(f'Staged {len(packages)+1} NuGet/tool and {len(unique)} npm archives (all optional platforms included).')


def verify(bundle):
    manifest = json.loads((bundle / 'manifest.json').read_text())
    if manifest['locks'] != {name: digest((ROOT / name).read_bytes()) for name in LOCKS}:
        raise ValueError('Bundle lock/tool/SDK pins differ from source')
    for record in manifest['files']:
        name = record['file']
        if not re.fullmatch(r'(nuget/[a-z0-9_.-]+\.nupkg|npm/[a-f0-9]{64}\.tgz)', name):
            raise ValueError('Unsafe bundle path')
        path = bundle / name
        if path.is_symlink() or bundle.resolve() not in path.resolve().parents:
            raise ValueError('External bundle artifact')
        data = path.read_bytes()
        if digest(data) != record['sha256']:
            raise ValueError('Bundle checksum mismatch')
        verify_integrity(data, record['integrity'])
    return manifest


def replay(args):
    manifest = verify(args.bundle)
    state = new_directory(args.state)
    # Source export is from THIS authoritative source, never canonical or private history.
    spec = importlib.util.spec_from_file_location('export', ROOT / 'scripts/prepare-session.py')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    module.export_session(ROOT, state / 'source')
    home = state / 'home'
    home.mkdir()
    config = home / '.nuget/NuGet/NuGet.Config'
    config.parent.mkdir(parents=True)
    config.write_text('<configuration><packageSources><clear/><add key="local" value="' +
                      escape(str((args.bundle / 'nuget').resolve()), {'"': '&quot;'}) +
                      '"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>')
    for name in ('npmrc', 'global-npmrc'):
        (state / name).touch()
    env = {'PATH': str(args.node_bin.resolve()) + ':' + os.defpath, 'HOME': str(home),
           'DOTNET_ROOT': str(args.dotnet.resolve().parent), 'DOTNET_CLI_HOME': str(home),
           'NUGET_PACKAGES': str(state / 'packages'), 'NUGET_HTTP_CACHE_PATH': str(state / 'http'),
           'NUGET_PLUGINS_CACHE_PATH': str(state / 'plugins'),
           'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE': '1',
           'DOTNET_GENERATE_ASPNET_CERTIFICATE': 'false', 'DOTNET_CLI_USE_MSBUILD_SERVER': '0',
           'MSBUILDDISABLENODEREUSE': '1', 'UseSharedCompilation': 'false',
           'npm_config_cache': str(state / 'npm-cache'), 'npm_config_offline': 'true',
           'npm_config_audit': 'false', 'npm_config_fund': 'false',
           'npm_config_userconfig': str(state / 'npmrc'), 'npm_config_globalconfig': str(state / 'global-npmrc')}
    # Wrappers also reapply isolation when the relational runner clears its environment.
    for name, binary in [('dotnet', args.dotnet.resolve()), ('npm', args.node_bin.resolve() / 'npm')]:
        wrapper = state / name
        content = '#!' + sys.executable + '\nimport os, sys\nenv = ' + repr(env) + '\n'
        content += 'for key in ' + repr(('Database__Provider', 'ConnectionStrings__DefaultConnection',
                    'AppSettings__Token', 'Cors__AllowedOrigins', 'ASPNETCORE_ENVIRONMENT',
                    'ASPNETCORE_URLS', 'Logging__LogLevel__Default', 'ERP_SYNTHETIC_PG',
                    'ERP_SYNTHETIC_BROWSER', 'ERP_SYNTHETIC_BROWSER_ROOT')) + ':\n'
        content += '    if key in os.environ: env[key] = os.environ[key]\n'
        content += 'os.execve(' + repr(str(binary)) + ', [' + repr(str(binary)) + ', *sys.argv[1:]], env)\n'
        wrapper.write_text(content)
        wrapper.chmod(0o700)
    npm = str(state / 'npm')
    for record in manifest['files']:
        if record['file'].startswith('npm/'):
            subprocess.run([npm, 'cache', 'add', str((args.bundle / record['file']).resolve())], env=env, check=True)
    command = ['make', 'DOTNET=' + str(state / 'dotnet'), 'NPM=' + npm]
    if args.pg_bin:
        command.append('PG_BIN=' + str(args.pg_bin.resolve()))
    for target in ['install', 'format', 'check', 'licenses'] + (['test-relational'] if args.pg_bin else []):
        subprocess.run(command + [target], cwd=state / 'source', env=env, check=True)
    print('Replay passed; network disablement, Linux/native/browser/runtime proof must be evidenced separately.')
    print('Generated source/caches retained at', state)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='action', required=True)
    stage = sub.add_parser('prepare')
    stage.add_argument('--ca-bundle', type=Path, help='optional public OS CA bundle; TLS verification stays enabled')
    stage.add_argument('--output', type=Path, required=True)
    stage.add_argument('--npm-cache', type=Path, help='optional isolated public npm content cache; integrity verified')
    stage.add_argument('--nuget-cache', type=Path, required=True, help='isolated public cache only')
    check = sub.add_parser('verify')
    check.add_argument('--bundle', type=Path, required=True)
    run = sub.add_parser('replay')
    run.add_argument('--bundle', type=Path, required=True)
    run.add_argument('--state', type=Path, required=True)
    run.add_argument('--dotnet', type=Path, required=True, help='raw public SDK binary, not a cache wrapper')
    run.add_argument('--node-bin', type=Path, required=True)
    run.add_argument('--pg-bin', type=Path)
    args = parser.parse_args()
    global CA_BUNDLE
    CA_BUNDLE = getattr(args, 'ca_bundle', None)
    try:
        if args.action == 'prepare':
            prepare(args.output, args.nuget_cache, args.npm_cache)
        elif args.action == 'verify':
            print('Verified package archives:', len(verify(args.bundle)['files']))
        else:
            replay(args)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        # No inherited environment, credentials or package-manager diagnostics echoed here.
        parser.exit(1, type(error).__name__ + ': dependency preparation/replay failed; inspect isolated logs.\n')


if __name__ == '__main__':
    main()
