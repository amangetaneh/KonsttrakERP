# ERP client

React inventory and equipment management UI, built with Vite. Use Node.js 22.24.0 and npm 10.9.9, as pinned by the project.

Follow the [root README](../../README.md) for PostgreSQL setup, the root `.env.example`, and the two-terminal development workflow. SQL Server is an optional legacy path. From the repository root:

```sh
make install
make run-client
npm --prefix ERP/client test
npm --prefix ERP/client run lint
npm --prefix ERP/client run format:check
npm --prefix ERP/client run build
```

The production bundle is written to `dist/`. `VITE_API_URL` is public browser configuration; it must never contain credentials. Spreadsheet imports accept `.xlsx` files with unique header names and at least one data row; legacy `.xls` files must first be saved as `.xlsx`.

License: **MIT**. See the [root LICENSE](../../LICENSE).
