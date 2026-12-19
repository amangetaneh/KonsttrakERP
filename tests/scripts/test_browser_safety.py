"""Safety boundaries for the reusable synthetic browser runner (no browser dependency needed)."""
import importlib.util
import os
from pathlib import Path
import socket
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("browser_smoke", ROOT / "scripts/test-browser.py")
browser = importlib.util.module_from_spec(spec)
spec.loader.exec_module(browser)


class BrowserSafetyTests(unittest.TestCase):
    def test_settings_are_generated_not_inherited(self):
        with patch.dict(os.environ, {"ConnectionStrings__DefaultConnection": "synthetic-inherited-value",
                                     "AppSettings__Token": "synthetic-inherited-value",
                                     "PGSERVICE": "synthetic-user-service", "PGOPTIONS": "synthetic-options"}):
            env = browser.clean_environment(Path("/synthetic/home"), Path("/synthetic/browser"))
        self.assertEqual(env["HOME"], "/synthetic/home")
        self.assertEqual(env["PLAYWRIGHT_BROWSERS_PATH"], "/synthetic/browser")
        for key in ("ConnectionStrings__DefaultConnection", "AppSettings__Token", "PGSERVICE", "PGOPTIONS"):
            self.assertNotIn(key, env)

    def test_occupied_listener_is_refused_and_left_running(self):
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            listener.listen(1)
            port = listener.getsockname()[1]
            with self.assertRaises(OSError):
                browser.require_free_ports((port,))
            self.assertEqual(listener.getsockname()[1], port)

    def test_closed_server_port_can_be_reused_immediately(self):
        with socket.socket() as listener:
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            listener.bind(("127.0.0.1", 0))
            listener.listen(1)
            port = listener.getsockname()[1]
            with socket.create_connection(("127.0.0.1", port)) as client:
                accepted, _ = listener.accept()
                with accepted:
                    accepted.shutdown(socket.SHUT_WR)
                    self.assertEqual(client.recv(1), b"")
        browser.require_free_ports((port,))

    def test_failed_api_startup_stops_owned_process(self):
        with tempfile.TemporaryDirectory() as scratch:
            with patch.object(browser.subprocess, "Popen") as launch:
                process = launch.return_value
                process.poll.return_value = 1
                with self.assertRaises(RuntimeError):
                    browser.start_api("/synthetic/dotnet", {}, Path(scratch), None)
                process.terminate.assert_called_once()
                process.wait.assert_called_once()
