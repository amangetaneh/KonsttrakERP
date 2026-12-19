#!/usr/bin/env python3
"""Synthetic localhost smoke. Reset means replace this runner's entire private cluster."""
import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import importlib.util
import json
import os
import re
from pathlib import Path
import secrets
import shutil
import socket
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parent.parent
API = "http://localhost:5067"
CLIENT = "http://localhost:5173"
SPEC = importlib.util.spec_from_file_location("relational", ROOT / "scripts/test-relational.py")
rel = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(rel)


def clean_environment(home, browser_path):
    # No inherited credentials, PG options, app settings, .env or browser profile.
    env = {"PATH": os.defpath, "HOME": str(home), "LC_ALL": "C.UTF-8", "TZ": "UTC",
           "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false"}
    if browser_path:
        env["PLAYWRIGHT_BROWSERS_PATH"] = str(browser_path.resolve())
    return env


def require_free_ports(ports=(5067, 5173)):
    for port in ports:
        with socket.socket() as listener:
            # Permit the previous owned server's TIME_WAIT sockets, never a live listener.
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            listener.bind(("127.0.0.1", port))


class BuiltClientHandler(SimpleHTTPRequestHandler):
    def log_message(self, *_args):
        pass

    def do_GET(self):
        # SPA routes use the built index; never serve the repository or a directory listing.
        target = Path(self.translate_path(self.path))
        if not target.is_file():
            self.path = "/index.html"
        super().do_GET()


def start_api(dotnet, env, runtime, log):
    process = subprocess.Popen([dotnet, str(ROOT / "ERP/bin/Debug/net8.0/ERP.dll")],
                               cwd=runtime, env=env, stdout=log, stderr=log)
    try:
        for _ in range(200):
            if process.poll() is not None:
                raise RuntimeError("API startup")
            try:
                rel.request(API, "/api/employee/initialization-status")
                return process
            except (urllib.error.URLError, TimeoutError):
                time.sleep(.1)
        raise RuntimeError("API timeout")
    except BaseException:
        rel.stop_api(process)
        raise


def smoke(args, out):
    from playwright.sync_api import sync_playwright, expect
    result = {"uid": os.getuid(), "passed": False, "checks": [], "requestCount": 0,
              "externalRequests": 0, "pageErrors": 0, "consoleErrors": 0, "unexpectedHttpErrors": 0,
              "expectedUnauthorizedResponses": 0, "pageErrorDetails": [], "consoleErrorDetails": [], "cleanup": {}}
    phase = "prerequisites"
    api = server = thread = None
    binaries = {n: str((args.pg_bin / n).resolve()) for n in ("postgres", "initdb", "pg_ctl", "psql")}
    try:
        require_free_ports()
        if any(not Path(p).is_file() for p in binaries.values()):
            raise RuntimeError("Missing public PostgreSQL binaries")
        if not (ROOT / "ERP/client/dist/index.html").is_file():
            raise RuntimeError("Build client first")
        with tempfile.TemporaryDirectory(prefix="erp-ui-", dir="/private/tmp" if Path("/private/tmp").is_dir() else None) as directory:
            scratch = Path(directory)
            scratch.chmod(0o700)
            data, sockets, runtime, home = (scratch / n for n in ("data", "socket", "runtime", "home"))
            for path in (sockets, runtime, home):
                path.mkdir(mode=0o700)
            (runtime / "UploadedFiles").mkdir(mode=0o700)
            # Cleanup proof: generated artifact is confined to the disposable content root.
            (runtime / "UploadedFiles/SYNTHETIC-ONLY.txt").write_text("SYNTHETIC ONLY cleanup probe\n")
            env = clean_environment(home, args.browser_path)
            database = "erp_ui_test_" + uuid.uuid4().hex
            result["databaseIdentifier"] = database
            (scratch / "owned-database").write_text(database)
            try:
                phase = "fresh socket-only cluster and migration"
                result["postgresVersion"] = rel.run([binaries["postgres"], "--version"], env, phase)
                rel.run([binaries["initdb"], "-D", str(data), "--no-locale", "--encoding=UTF8",
                         "--username=erp_synthetic", "--auth-local=trust", "--auth-host=reject"], env, phase)
                rel.run([binaries["pg_ctl"], "-D", str(data), "-l", str(scratch / "pg.log"),
                         "-o", f"-k '{sockets}' -h '' -p 5432", "-w", "start"], env, phase)

                def sql(statement):
                    return rel.run([binaries["psql"], "-X", "-w", "-h", str(sockets), "-p", "5432",
                                    "-U", "erp_synthetic", "-d", "postgres", "-v", "ON_ERROR_STOP=1",
                                    "-At", "-c", statement], env, "owned cluster SQL")

                sql("CREATE DATABASE " + database)
                assert sql("SHOW listen_addresses") == ""
                env.update({"Database__Provider": "PostgreSql",
                            "ConnectionStrings__DefaultConnection": f"Host={sockets};Port=5432;Database={database};Username=erp_synthetic",
                            "AppSettings__Token": secrets.token_hex(64), "Cors__AllowedOrigins": CLIENT,
                            "ASPNETCORE_ENVIRONMENT": "Development", "ASPNETCORE_URLS": API,
                            "Logging__LogLevel__Default": "Warning",
                            "ERP_SYNTHETIC_BROWSER": "1", "ERP_SYNTHETIC_BROWSER_ROOT": str(scratch)})
                rel.run([args.dotnet, "ef", "database", "update", "--project", "ERP", "--context", "PostgreSqlDataContext", "--no-build"], env, phase)
                result["checks"].append("new random database migrated in private socket-only C-locale cluster")
                with (scratch / "api.log").open("w") as log:
                    api = start_api(args.dotnet, env, runtime, log)
                    assert rel.request(API, "/api/employee/initialization-status")["initialized"] is False
                    result["checks"].append("reset starts uninitialized with no previous account")
                    server = ThreadingHTTPServer(("127.0.0.1", 5173), partial(BuiltClientHandler, directory=str(ROOT / "ERP/client/dist")))
                    thread = threading.Thread(target=server.serve_forever, daemon=True)
                    thread.start()
                    # The driver and browser inherit only explicit public runtime settings,
                    # preventing inherited Playwright debug options from logging filled credentials.
                    browser_env = clean_environment(home, args.browser_path)
                    os.environ.clear()
                    os.environ.update(browser_env)
                    with sync_playwright() as pw:
                        browser = pw.chromium.launch(headless=True, env=browser_env)
                        result["browserVersion"] = browser.version
                        result["browserExecutable"] = pw.chromium.executable_path
                        try:
                            context = browser.new_context(viewport={"width": 1440, "height": 1000})
                            page = context.new_page()
                            expected_denial = False
                            password = ""

                            def diagnostic(message):
                                text = str(message)
                                for value in (password, env["AppSettings__Token"], env["ConnectionStrings__DefaultConnection"]):
                                    if value:
                                        text = text.replace(value, "[redacted]")
                                text = re.sub(r"[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]+", "[redacted]", text)
                                if re.search(r"token|password|secret|authorization|bearer|connectionstring", text, re.I):
                                    return "[credential-shaped diagnostic suppressed]"
                                return text[:1000]

                            def page_error(error):
                                result["pageErrors"] += 1
                                result["pageErrorDetails"].append({"phase": phase, "message": diagnostic(error)})

                            def console_error(message):
                                if message.type == "error" and not (expected_denial and "401" in message.text):
                                    result["consoleErrors"] += 1
                                    result["consoleErrorDetails"].append({"phase": phase, "message": diagnostic(message.text)})

                            def observe(route):
                                host = urllib.parse.urlsplit(route.request.url).hostname
                                result["requestCount"] += 1
                                if host not in ("localhost", "127.0.0.1", "::1"):
                                    result["externalRequests"] += 1
                                    route.abort()
                                else:
                                    route.continue_()

                            def response(response):
                                if response.status >= 400:
                                    path = urllib.parse.urlsplit(response.url).path.lower()
                                    if expected_denial and response.status == 401 and path == "/api/site/1":
                                        result["expectedUnauthorizedResponses"] += 1
                                    else:
                                        result["unexpectedHttpErrors"] += 1

                            context.route("**/*", observe)
                            context.on("response", response)
                            page.on("pageerror", page_error)
                            # Chromium logs an error for the two intentional 401 fetches; count these separately.
                            page.on("console", console_error)

                            def api_denied():
                                nonlocal expected_denial
                                expected_denial = True
                                try:
                                    status = page.evaluate("""async base => {
                                        const token = localStorage.getItem('token');
                                        const headers = token ? {Authorization: 'Bearer ' + token} : {};
                                        return (await fetch(base + '/api/site/1', {headers})).status;
                                    }""", API)
                                    assert status == 401
                                    page.wait_for_load_state("networkidle")
                                finally:
                                    expected_denial = False

                            def protected_denied():
                                page.goto(CLIENT + "/site", wait_until="networkidle")
                                expect(page.get_by_text("Sorry, We Cannot Seem To Find What You Requested.", exact=True)).to_be_visible()
                                expect(page.get_by_text("SYNTHETIC ONLY Site", exact=True)).to_have_count(0)
                                expect(page.get_by_text("Logout", exact=True)).to_have_count(0)

                            phase = "anonymous navigation"
                            protected_denied()
                            api_denied()
                            result["checks"].append("anonymous protected route denied by existing UI and API returns 401")
                            phase = "browser initialization"
                            page.goto(CLIENT + "/login", wait_until="networkidle")
                            password = secrets.token_urlsafe(32)
                            page.get_by_placeholder("Enter Admin Password").fill(password)
                            with page.expect_response(lambda r: urllib.parse.urlsplit(r.url).path.lower() == "/api/employee/initialize" and r.request.method == "POST") as initialized:
                                page.get_by_role("button", name="Initialize Admin", exact=True).click()
                            assert initialized.value.status == 200
                            employee_id = initialized.value.json()["employeeId"]
                            expect(page.get_by_text("Database is initialized.", exact=False)).to_be_visible()
                            result["checks"].append("one admin initialized through browser using ephemeral password")
                            phase = "test-only fixture seed and reseed refusal"
                            rel.stop_api(api)
                            api = None
                            seed = [args.dotnet, "test", "tests/ERP.Tests/ERP.Tests.csproj", "--no-build", "--no-restore",
                                    "--filter", "FullyQualifiedName~SyntheticFixtureTests.SeedOwnedBrowserDatabase"]
                            seed_output = rel.run(seed, env, "owned synthetic seed")
                            assert re.search(r"Passed:\s+1, Skipped:\s+0", seed_output)
                            result["fixtureSeedPassed"] = 1
                            refused = subprocess.run(seed, cwd=ROOT, env=env, capture_output=True, text=True, timeout=120)
                            assert refused.returncode != 0
                            assert re.search(r"Failed:\s+1, Passed:\s+0", refused.stdout)
                            result["expectedReseedRefusals"] = 1
                            result["checks"].append("test-only builders seeded all fixture families; nonempty reseed refused")
                            api = start_api(args.dotnet, env, runtime, log)
                            phase = "browser login and protected navigation"
                            page.get_by_placeholder("Enter Username").fill("admin")
                            page.get_by_placeholder("Enter Password", exact=True).fill(password)
                            page.get_by_role("button", name="Login", exact=True).click()
                            page.wait_for_url(CLIENT + "/")
                            assert page.evaluate("Boolean(localStorage.getItem('token') && localStorage.getItem('data'))")
                            result["checks"].append("browser login stores a session without recording its values")
                            expect(page.get_by_role("img", name="Help", exact=True)).to_be_visible()
                            page.wait_for_load_state("networkidle")
                            result["checks"].append("login landing dashboard renders its real card components")
                            # First admin has no site initially; establish it through the public API.
                            status = page.evaluate("""async data => {
                                const headers = {'Content-Type':'application/json', Authorization:'Bearer '+localStorage.getItem('token')};
                                const sites = await (await fetch(data.base+'/api/site', {headers})).json();
                                const site = sites.find(s => s.name === 'SYNTHETIC ONLY Site');
                                return (await fetch(data.base+'/api/employee/changesite', {method:'POST', headers,
                                    body:JSON.stringify({employeeId:data.employee, employeeSiteId:site.siteId})})).status;
                            }""", {"base": API, "employee": employee_id})
                            assert status == 200
                            page.goto(CLIENT + "/site", wait_until="networkidle")
                            expect(page.get_by_text("SYNTHETIC ONLY Site", exact=True)).to_be_visible()
                            expect(page.get_by_text("SYNTHETIC ONLY Destination", exact=True)).to_be_visible()
                            page.screenshot(path=str(out / "sites.png"), full_page=True)
                            result["checks"].append("protected browser site list displays seeded synthetic sites")
                            page.reload(wait_until="networkidle")
                            expect(page.get_by_text("SYNTHETIC ONLY Site", exact=True)).to_be_visible()
                            result["checks"].append("reload restores authenticated protected navigation")
                            phase = "logout and session clearing"
                            page.get_by_text("admin", exact=True).click()
                            page.get_by_text("Logout", exact=True).click()
                            page.wait_for_url(CLIENT + "/login")
                            assert page.evaluate("localStorage.getItem('token') === null && localStorage.getItem('data') === null")
                            result["checks"].append("visible logout clears token and data and returns to login")
                            protected_denied()
                            api_denied()
                            page.reload(wait_until="networkidle")
                            expect(page.get_by_text("Sorry, We Cannot Seem To Find What You Requested.", exact=True)).to_be_visible()
                            page.screenshot(path=str(out / "logged-out.png"), full_page=True)
                            result["checks"].append("after logout protected navigation/reload denied and API returns 401 without saved authorization")
                            context.close()
                            phase = "fresh browser context"
                            fresh = browser.new_context()
                            fresh.route("**/*", observe)
                            fresh.on("response", response)
                            fresh_page = fresh.new_page()
                            fresh_page.on("pageerror", page_error)
                            fresh_page.on("console", console_error)
                            fresh_page.goto(CLIENT + "/login", wait_until="networkidle")
                            assert fresh_page.evaluate("localStorage.length === 0 && sessionStorage.length === 0")
                            assert fresh.cookies() == []
                            expect(fresh_page.get_by_placeholder("Enter Username")).to_be_visible()
                            fresh.close()
                            result["checks"].append("new browser context has no cookies, local storage or session storage")
                        finally:
                            browser.close()
                    assert result["expectedUnauthorizedResponses"] == 2
                    assert all(result[k] == 0 for k in ("externalRequests", "pageErrors", "consoleErrors", "unexpectedHttpErrors"))
                    result["checks"].append("all observed browser requests loopback; no unexpected HTTP/page/console errors")
            finally:
                rel.stop_api(api)
                result["cleanup"]["apiStopped"] = api is None or api.poll() is not None
                if server:
                    server.shutdown()
                    server.server_close()
                    thread.join(timeout=5)
                result["cleanup"]["clientStopped"] = thread is None or not thread.is_alive()
                rel.stop_cluster(data, scratch, binaries, env)
                result["cleanup"]["clusterStopped"] = not (data / "postmaster.pid").exists()
        result["cleanup"]["clusterDatabaseUploadsHomeDeleted"] = not scratch.exists()
        assert all(result["cleanup"].values())
        result["checks"].append("API/client/browser stopped; generated cluster/database/uploads/profile/home deleted")
        result["passed"] = True
    except Exception as error:
        # Playwright errors can quote filled values. Persist phase/type only, never bodies/headers/traces.
        result["failurePhase"] = phase
        result["failureType"] = type(error).__name__
    finally:
        if "scratch" in locals():
            result["cleanup"]["clusterDatabaseUploadsHomeDeleted"] = not scratch.exists()
        result["checkCount"] = len(result["checks"])
        (out / "result.json").write_text(json.dumps(result, indent=2) + "\n")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pg-bin", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--browser-path", type=Path, required=True, help="already provisioned Playwright browser directory")
    parser.add_argument("--output", type=Path, required=True, help="new safe evidence directory outside source")
    args = parser.parse_args()
    if os.getuid() == 0:
        parser.error("run application/browser/PostgreSQL tests as a normal user")
    if not args.browser_path.is_dir():
        parser.error("provisioned browser directory missing")
    args.dotnet = shutil.which(args.dotnet)
    if not args.dotnet:
        parser.error("pinned dotnet executable missing")
    output = args.output.resolve()
    if output == ROOT or ROOT in output.parents or output.exists():
        parser.error("output must be a new directory outside source")
    output.mkdir(parents=True, mode=0o700)
    result = smoke(args, output)
    print(json.dumps(result, indent=2))
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
