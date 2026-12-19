#!/bin/bash
# 更新已安装的站点。先核对上一次保存的配置，保留管理员手工做过的调整。
# 从本次审核过的工作目录读取配置和发布工具，保留站点公钥和现有清单。
set -euo pipefail
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
umask 027
base=/srv/sidetto
site=/etc/nginx/conf.d/sidetto.conf
test "$EUID" -eq 0
exec 9>"$base/ops/publish.lock"
flock -n 9
cmp "$base/ops/site.conf" "$site"
for asset in http.conf https.conf README.md publish.sh apply-site.sh; do
    test -f "$asset" && test ! -L "$asset" || exit 1
done
bash -n publish.sh
install -d -o root -g www-data -m 0750 "$base"/public/{v2,v2/manifests}
cat http.conf https.conf > "$base/ops/next.conf"
install -m 0600 "$site" "$base/archive/site.previous.conf"
restore_site() {
    trap - ERR
    install -m 0644 "$base/archive/site.previous.conf" "$site"
    nginx -t && systemctl reload nginx
}
trap restore_site ERR
install -m 0644 "$base/ops/next.conf" "$site"
nginx -t
systemctl reload nginx
sleep 1
for name in notices updates; do
    curl -fsS --resolve sidetto.scumaker.com:443:127.0.0.1 --max-time 6 "https://sidetto.scumaker.com/v1/$name.json" |
        cmp - "$base/public/v1/$name.json"
done
trap - ERR
mv -T "$base/ops/next.conf" "$base/ops/site.conf"
install -m 0600 http.conf https.conf README.md "$base/ops/"
install -m 0700 apply-site.sh publish.sh "$base/ops/"
