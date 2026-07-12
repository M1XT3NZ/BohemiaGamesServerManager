# Linux Installation

Publish:

```bash
dotnet publish src/BohemiaServerManager.Web -c Release -o /opt/bohemia-server-manager
```

Create user and directories:

```bash
sudo useradd --system --home /var/lib/bohemia-server-manager --shell /usr/sbin/nologin bsm
sudo mkdir -p /var/lib/bohemia-server-manager /var/log/bohemia-server-manager /srv/game-servers /opt/steamcmd
sudo chown -R bsm:bsm /var/lib/bohemia-server-manager /var/log/bohemia-server-manager /srv/game-servers /opt/steamcmd
```

## systemd

Example unit:

```ini
[Unit]
Description=Bohemia Server Manager
After=network-online.target
Wants=network-online.target

[Service]
WorkingDirectory=/opt/bohemia-server-manager
ExecStart=/usr/bin/dotnet /opt/bohemia-server-manager/BohemiaServerManager.Web.dll
Restart=always
RestartSec=10
User=bsm
Group=bsm
Environment=ASPNETCORE_URLS=http://127.0.0.1:5000

[Install]
WantedBy=multi-user.target
```

Enable:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now bohemia-server-manager
```

## Nginx Reverse Proxy

```nginx
server {
    listen 443 ssl http2;
    server_name manager.example.com;

    location / {
        proxy_pass http://127.0.0.1:5000;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
```
