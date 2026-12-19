.PHONY: install run run-api run-client build test lint format db-update check test-sql test-relational licenses install-legacy build-legacy lint-legacy format-legacy
BROWSER_PYTHON ?= python3
DOTNET ?= dotnet
NPM ?= npm
DB_CONTEXT ?= PostgreSqlDataContext
LEGACY_PROJECT = legacy/ERP.Legacy/ERP.Legacy.csproj

install:
	$(DOTNET) restore ERP.sln --locked-mode
	$(DOTNET) tool restore
	$(NPM) --prefix ERP/client ci

run: run-api

run-api:
	./scripts/with-env.sh $(DOTNET) run --project ERP --no-launch-profile

run-client:
	./scripts/with-env.sh $(NPM) --prefix ERP/client start

db-update:
	@test "$(DB_CONTEXT)" = PostgreSqlDataContext || (echo "Use make db-update-legacy for SQL Server"; exit 1)
	./scripts/with-env.sh $(DOTNET) ef database update --project ERP --context $(DB_CONTEXT)

build:
	$(DOTNET) build ERP.sln --no-restore
	$(NPM) --prefix ERP/client run build

test:
	$(DOTNET) test ERP.sln --no-restore
	$(NPM) --prefix ERP/client test
	python3 -m unittest discover -s tests/scripts

lint:
	$(DOTNET) format ERP.sln --verify-no-changes --no-restore
	$(NPM) --prefix ERP/client run lint
	$(NPM) --prefix ERP/client run format:check
	python3 scripts/check-secrets.py
	python3 scripts/check-licenses.py --check

format:
	$(DOTNET) format ERP.sln --no-restore
	$(NPM) --prefix ERP/client run format

check: build test lint

test-sql:
	DOTNET="$(DOTNET)" ./scripts/test-sql.sh

# Explicit public server binaries; the runner initializes/deletes only its own cluster.
test-relational:
	python3 scripts/test-relational.py --dotnet "$(DOTNET)" --pg-bin "$(PG_BIN)"

licenses:
	python3 scripts/check-licenses.py

# Explicit legacy tooling; never required to run PostgreSQL tests or start the app.
install-legacy:
	$(DOTNET) restore tests/ERP.SqlServer.Tests/ERP.SqlServer.Tests.csproj --locked-mode

build-legacy:
	$(DOTNET) build tests/ERP.SqlServer.Tests/ERP.SqlServer.Tests.csproj --no-restore

lint-legacy:
	$(DOTNET) format tests/ERP.SqlServer.Tests/ERP.SqlServer.Tests.csproj --verify-no-changes --no-restore

format-legacy:
	$(DOTNET) format tests/ERP.SqlServer.Tests/ERP.SqlServer.Tests.csproj --no-restore

# Explicit test-only reset: owns a new disposable cluster; never loads .env.
.PHONY: test-browser
test-browser:
	$(BROWSER_PYTHON) scripts/test-browser.py --dotnet "$(DOTNET)" --pg-bin "$(PG_BIN)" --browser-path "$(BROWSER_PATH)" --output "$(BROWSER_OUTPUT)"

.PHONY: run-api-legacy db-update-legacy
run-api-legacy:
	./scripts/with-env.sh $(DOTNET) run --project $(LEGACY_PROJECT) --no-launch-profile

db-update-legacy:
	./scripts/with-env.sh $(DOTNET) ef database update --project $(LEGACY_PROJECT) --context DataContext
