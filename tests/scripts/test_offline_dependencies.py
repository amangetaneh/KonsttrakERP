"""Synthetic integrity and destination checks; no package downloads."""
import base64
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('offline', Path(__file__).resolve().parents[2] / 'scripts/offline-dependencies.py')
offline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(offline)


class OfflineDependenciesTests(unittest.TestCase):
    def test_integrity_detects_corruption(self):
        integrity = 'sha512-' + base64.b64encode(hashlib.sha512(b'synthetic').digest()).decode()
        offline.verify_integrity(b'synthetic', integrity)
        with self.assertRaises(ValueError):
            offline.verify_integrity(b'corrupted', integrity)

    def test_private_download_refused_before_request(self):
        with patch.object(offline.urllib.request, 'urlopen') as request:
            with self.assertRaises(ValueError):
                offline.public_download('https://private.example/package')
            request.assert_not_called()

    def test_existing_directory_preserved(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)
            (path / 'keep').write_text('synthetic')
            with self.assertRaises(ValueError):
                offline.new_directory(path)
            self.assertEqual('synthetic', (path / 'keep').read_text())

    def test_repository_destination_refused(self):
        with self.assertRaises(ValueError):
            offline.new_directory(offline.ROOT / 'package-cache')

    def test_bundle_refuses_traversal(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / 'lock.json').write_text('synthetic')
            manifest = {'locks': {'lock.json': offline.digest(b'synthetic')},
                        'files': [{'file': '../outside', 'sha256': 'unused', 'integrity': 'unused'}]}
            (root / 'manifest.json').write_text(json.dumps(manifest))
            with patch.object(offline, 'ROOT', root), patch.object(offline, 'LOCKS', ['lock.json']):
                with self.assertRaisesRegex(ValueError, 'Unsafe bundle path'):
                    offline.verify(root)

    def test_bundle_refuses_stale_pins(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / 'lock.json').write_text('new-pin')
            (root / 'manifest.json').write_text(json.dumps({'locks': {'lock.json': 'old-pin'}, 'files': []}))
            with patch.object(offline, 'ROOT', root), patch.object(offline, 'LOCKS', ['lock.json']):
                with self.assertRaisesRegex(ValueError, 'pins differ'):
                    offline.verify(root)

    def test_gzip_catalog_decoded(self):
        data = offline.gzip.compress(b'{"synthetic": true}')
        with patch.object(offline, 'public_download', return_value=data):
            self.assertEqual({'synthetic': True}, offline.public_json('synthetic'))
