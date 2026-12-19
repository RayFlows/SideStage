#!/bin/sh
# Certbot 为本域名换证后才重载，其他站点仍由各自的钩子处理。
set -eu
if [ "${RENEWED_LINEAGE:-}" = /etc/letsencrypt/live/sidetto.scumaker.com ]; then
    /usr/sbin/nginx -t
    /usr/bin/systemctl reload nginx
fi
