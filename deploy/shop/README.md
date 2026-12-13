# Deploying the shop API

The shop shares one small VPS with ESS Portal. The server setup, Caddy, PostgreSQL, secrets, deploy
script and backups live in the **ESS-Portal** repo under `deploy/`; follow `deploy/README.md` there first.
`make-secrets.sh` already creates the shop's database role and secrets.

Then, on the server:

```bash
sudo install -d /opt/nexus/apps/shop
sudo cp deploy/shop/compose.yml /opt/nexus/apps/shop/
sudo cp deploy/shop/shop.caddy /opt/nexus/caddy/sites/
sudo docker restart nexus-caddy
sudo /opt/nexus/bin/deploy.sh shop <commit-sha-on-master>
```

Optional: set `SHOP_FRONTEND_ORIGIN=https://your-storefront` in `/opt/nexus/apps/shop/.env` to allow a
browser front end (CORS). Without it, no cross-origin browser calls are allowed.

| Container | Limits | Writable paths |
|---|---|---|
| `shop` | 384 MB, non-root, read-only root FS, no capabilities | `/keys` (Data Protection), `/uploads` (profile photos), `/tmp` |

The catalog is refreshed in the background every `Catalog:RefreshMinutes` (default 10). Requests never
call the suppliers. If a supplier is down, its last good products keep being served.
