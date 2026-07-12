# Docker Deployment

Build:

```bash
docker build -t bohemia-server-manager .
```

Run:

```bash
docker run --rm -p 8080:8080 \
  -v bsm-data:/app/Data \
  -v bsm-logs:/app/logs \
  -v /srv/game-servers:/servers \
  -v /opt/steamcmd:/steamcmd \
  bohemia-server-manager
```

Docker is useful for the web manager. Running game servers directly on the host is still recommended when you need native service integration, filesystem permissions, and predictable process control.
