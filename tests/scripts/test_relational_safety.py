"""Synthetic guard checks: never connect to a real database."""
import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('relational', Path(__file__).resolve().parents[2] / 'scripts/test-relational.py')
runner = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runner)


class RelationalSafetyTests(unittest.TestCase):
    def test_unknown_database_refused(self):
        with self.assertRaises(ValueError):
            runner.checked_database('application_database', {'postgres', 'erp_test_synthetic'})
        self.assertEqual('erp_test_synthetic', runner.checked_database('erp_test_synthetic', {'erp_test_synthetic'}))

    def test_cleanup_refuses_external_cluster(self):
        with tempfile.TemporaryDirectory() as directory, patch.object(runner, 'run') as run:
            scratch = Path(directory)
            with self.assertRaises(ValueError):
                runner.stop_cluster(scratch.parent / 'existing', scratch, {}, {})
            run.assert_not_called()

    def test_cleanup_refuses_symlink(self):
        with tempfile.TemporaryDirectory() as directory, patch.object(runner, 'run') as run:
            scratch = Path(directory)
            (scratch / 'existing').mkdir()
            (scratch / 'data').symlink_to(scratch / 'existing')
            with self.assertRaises(ValueError):
                runner.stop_cluster(scratch / 'data', scratch, {}, {})
            run.assert_not_called()

    def test_cleanup_stops_only_generated_data(self):
        with tempfile.TemporaryDirectory() as directory, patch.object(runner, 'run') as run:
            scratch = Path(directory)
            data = scratch / 'data'
            data.mkdir()
            runner.stop_cluster(data, scratch, {'pg_ctl': 'synthetic-pg-ctl'}, {})
            run.assert_not_called()
            (data / 'postmaster.pid').touch()
            runner.stop_cluster(data, scratch, {'pg_ctl': 'synthetic-pg-ctl'}, {})
            self.assertEqual(['synthetic-pg-ctl', '-D', str(data), '-m', 'fast', '-w', 'stop'], run.call_args.args[0])
