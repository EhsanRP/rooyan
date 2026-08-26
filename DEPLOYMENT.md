# RooyanEventHandler — Ubuntu Deployment & Continuous Deployment Guide

Target: Ubuntu 24.04/26.04 LTS · .NET 10 · PostgreSQL (Docker) · Nginx + Let's Encrypt · Git-based CD

---

## 1. Server preparation (one-time)

```bash
# Updates + basics
sudo apt update && sudo apt upgrade -y
sudo apt install -y curl git ufw nginx

# .NET 10 SDK (needed to build on the server)
curl -L https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
export PATH="$PATH:$HOME/.dotnet"          # add to ~/.bashrc too
dotnet --version

# Optional but recommended: 2 GB swap (small servers OOM during builds)
sudo fallocate -l 2G /swapfile && sudo chmod 600 /swapfile
sudo mkswap /swapfile && sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab

# Firewall: SSH, HTTP, HTTPS only
sudo ufw allow OpenSSH && sudo ufw allow 80/tcp && sudo ufw allow 443/tcp
sudo ufw enable
```

### PostgreSQL via Docker (matches your dev setup)

```bash
# Docker engine
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER   # log out/in after this

mkdir -p /opt/rooyan/pgdata
docker run -d --name rooyan-pg --restart unless-stopped \
  -e POSTGRES_PASSWORD=<STRONG_PASSWORD> \
  -e POSTGRES_DB=rooyan_events \
  -v /opt/rooyan/pgdata:/var/lib/postgresql/data \
  -p 127.0.0.1:5432:5432 \
  postgres:17
```

> `-p 127.0.0.1:…` = DB reachable only from the server itself, never the internet.

---

## 2. Get the code onto the server

Push your local project to a Git remote (GitHub private repo is easiest):

```bash
# LOCAL machine, inside C:\Users\ehsan\Desktop\EventManager
git init && git add . && git commit -m "initial"
git remote add origin git@github.com:<you>/rooyan.git
git push -u origin main
```

On the server:

```bash
sudo mkdir -p /opt/rooyan && sudo chown $USER /opt/rooyan
git clone git@github.com:<you>/rooyan.git /opt/rooyan/src
```

(Server needs a deploy SSH key with read access to the repo.)

---

## 3. Production configuration

Create **appsettings.Production.json** next to each app's appsettings.json
(NOT committed to git). At minimum for the API:

```jsonc
// /opt/rooyan/src/backend/src/RooyanEventHandler.Api/appsettings.Production.json
{
  "ConnectionStrings": { "Default": "Host=localhost;Database=rooyan_events;Username=postgres;Password=<STRONG_PASSWORD>" },
  "Auth": { "Jwt": { "Key": "<64+ RANDOM CHARS — openssl rand -base64 64>" } },
  "Jobs": { "RunInApi": false },          // Worker runs separately in prod
  "Swagger": { "Enabled": false },        // no public Swagger in prod
  "Seed": { "Enabled": false }            // seed only if DB is empty anyway
}
```

Bots (client / admin / owner) — same pattern:

```jsonc
{
  "Telegram": { "BotToken": "<token>", "BotUsername": "<without @>" },
  "Backend": { "BaseUrl": "http://localhost:5000/",
               "ClientId": "<pair from provisioning>",
               "ClientSecret": "<one-time secret>" },
  "Bot": { "Mode": "Webhook", "BaseUrl": "https://bot.yourdomain.com" }
}
```

Owner bot additionally: `Auth:Username/Password` (platform login) and its own
`Bot:BaseUrl` (e.g. `https://ownerbot.yourdomain.com`).

---

## 4. Publish + systemd services

`/opt/rooyan/deploy.sh` (this IS your continuous-deployment script):

```bash
#!/usr/bin/env bash
set -euo pipefail
cd /opt/rooyan/src

git pull origin main

ROOT=/opt/rooyan/src/backend/src
publish() {  # $1 = project, $2 = service name, $3 = output dir
  dotnet publish "$ROOT/$1" -c Release -o "/opt/rooyan/apps/$3" --nologo -v q
  sudo systemctl restart "$2"
}

publish RooyanEventHandler.Api        rooyan-api     api
publish RooyanEventHandler.Worker     rooyan-worker  worker
publish RooyanEventHandler.Bot        rooyan-bot-client      client-bot
publish RooyanEventHandler.Bot.Admin  rooyan-bot-admin       admin-bot

cd /opt/rooyan/src/owner-bot/src/RooyanEventHandler.ServiceOwnerBot
dotnet publish -c Release -o /opt/rooyan/apps/owner-bot --nologo -v q
sudo systemctl restart rooyan-bot-owner

# Schema migrations (safe/idempotent)
cd /opt/rooyan/src/backend/src/RooyanEventHandler.Api
dotnet ef database update \
  --project ../RooyanEventHandler.Infrastructure \
  --no-build 2>/dev/null || \
  "$HOME/.dotnet/tools/dotnet-ef" database update \
  --project ../RooyanEventHandler.Infrastructure

echo "Deploy complete: $(date)"
```

```bash
chmod +x /opt/rooyan/deploy.sh
dotnet tool install -g dotnet-ef   # once
```

**Systemd unit** — `/etc/systemd/system/rooyan-api.service` (replicate the
pattern for the other five: rooyan-worker, rooyan-bot-client, rooyan-bot-admin,
rooyan-bot-owner):

```ini
[Unit]
Description=RooyanEventHandler API
After=network.target docker.service

[Service]
WorkingDirectory=/opt/rooyan/apps/api
ExecStart=/usr/bin/dotnet /opt/rooyan/apps/api/RooyanEventHandler.Api.dll --urls http://127.0.0.1:5000
Environment=ASPNETCORE_ENVIRONMENT=Production
Restart=always
RestartSec=5
User=www-data

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now rooyan-api rooyan-worker rooyan-bot-client rooyan-bot-admin rooyan-bot-owner
systemctl status rooyan-api
```

> Bots run with `--urls http://127.0.0.1:5100/5200/5300` (add to ExecStart) —
> Nginx forwards Telegram webhooks to them. In Webhook mode they register
> themselves on boot.

**DataProtection keys** (bot-token encryption) live in the app folder — back up
`/opt/rooyan/apps/api/dataprotection-keys/` or tokens can't be decrypted after
a redeploy that wipes it. `dotnet publish` doesn't delete it, so it survives
normal deploys.

---

## 5. Nginx + HTTPS

`/etc/nginx/sites-available/rooyan`:

```nginx
# API (Swagger disabled in prod)
server {
    server_name api.yourdomain.com;
    location / { proxy_pass http://127.0.0.1:5000; proxy_set_header Host $host; }
}

# Client bot webhook
server {
    server_name bot.yourdomain.com;
    location /webhook { proxy_pass http://127.0.0.1:5100; proxy_set_header Host $host; }
}

# Admin bot webhook
server {
    server_name adminbot.yourdomain.com;
    location /webhook { proxy_pass http://127.0.0.1:5200; proxy_set_header Host $host; }
}

# Owner bot webhook
server {
    server_name ownerbot.yourdomain.com;
    location /webhook { proxy_pass http://127.0.0.1:5300; proxy_set_header Host $host; }
}
```

```bash
sudo ln -s /etc/nginx/sites-available/rooyan /etc/nginx/sites-enabled/
sudo nginx -t && sudo systemctl reload nginx
sudo apt install -y certbot python3-certbot-nginx
sudo certbot --nginx -d api.yourdomain.com -d bot.yourdomain.com \
  -d adminbot.yourdomain.com -d ownerbot.yourdomain.com
# certbot auto-renews; Telegram REQUIRES valid HTTPS for webhooks
```

DNS first: A-records for all four subdomains → your server IP.

---

## 6. Continuous deployment — merging changes

**Daily flow:**

```
LOCAL (develop/test in Rider)
   │  git add . && git commit -m "…"
   │  git push origin main
   ▼
SERVER
   ssh user@server
   /opt/rooyan/deploy.sh        ← pull → publish → restart → migrate
```

That's the whole CD loop. Rules:

1. **Never edit code on the server** — server is deploy-only; all changes flow
   through Git. If you hotfixed on the server, port it back locally or it will
   be overwritten.
2. **DB schema changes**: create migration locally
   (`dotnet ef migrations add X`), commit it — `deploy.sh` applies it.
3. **Config changes** (appsettings.Production.json) are NOT in git — edit them
   on the server directly; they survive redeploys because publish never
   deletes extra files.
4. **Rollback**: `cd /opt/rooyan/src && git log --oneline` →
   `git checkout <old-sha>` → run `deploy.sh` again.
5. **Zero-downtime note**: `systemctl restart` causes ~2–5 s downtime per
   service. Acceptable at this scale; behind Nginx the API blip is brief.
6. **Logs**: `journalctl -u rooyan-api -f` (same for every service) — this is
   where your Serilog console output and the auth-failure warnings land.

Optional (later): point a GitHub Action at `deploy.sh` over SSH so every push
to `main` deploys automatically — the script above is already the exact
artifact it would call.

---

## 7. First-deployment checklist

- [ ] Postgres up (`docker ps`) and reachable
- [ ] `deploy.sh` ran without errors
- [ ] `systemctl status` green for all six services
- [ ] API: `curl http://localhost:5000/api/auth/login` returns 401 (not connection refused)
- [ ] Login with platform admin works via `https://api.yourdomain.com` (through Nginx)
- [ ] Each bot logs `WEBHOOK registered at …` (or LONG POLLING if still dev mode)
- [ ] Send `/start` in each bot — no 401/403 in `journalctl`
- [ ] Seed check: platform admin exists (first boot of an empty DB with Seed:Enabled once)
