FROM alpine:3.21

RUN apk add --no-cache sqlite
RUN mkdir -p /data && sqlite3 /data/app.db "VACUUM;" && chown 1654:1654 /data /data/app.db

VOLUME /data

CMD ["sh", "-c", "while true; do sleep 3600; done"]
