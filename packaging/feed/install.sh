#!/bin/bash
# 首次安装。只创建 Sidetto 的站点、续期钩子和服务目录，保留其他应用的配置。
# 从已核对的专用发布目录执行，两个初始清单均须为空。日常发布请单独运行 publish.sh。
set -euo pipefail
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
umask 027
test "$EUID" -eq 0
base=/srv/sidetto
domain=sidetto.scumaker.com
site=/etc/nginx/conf.d/sidetto.conf
hook=/etc/letsencrypt/renewal-hooks/deploy/reload-sidetto-nginx
for path in "$base" "$site" "$hook"; do
    if [ -e "$path" ] || [ -L "$path" ]; then echo "已存在，保留原位置 $path" >&2; exit 1; fi
done
for asset in http.conf https.conf reload.sh publish.sh apply-site.sh README.md public.pem updates.json notices.json; do
    test -f "$asset" && test ! -L "$asset" || exit 1
done
nginx -t
install -d -o root -g www-data -m 0750 "$base" "$base"/{acme,public,public/v1,public/v2,public/v2/manifests}
install -d -o root -g root -m 0700 "$base"/{ops,archive}
install -m 0600 http.conf https.conf public.pem README.md "$base/ops/"
install -m 0700 reload.sh publish.sh install.sh apply-site.sh "$base/ops/"
for name in notices updates; do
    jq -er .payload "$name.json" | base64 -d | jq -e '.items == []' >/dev/null
    "$base/ops/publish.sh" "$name" < "$name.json"
done

# 初次签发只加载 HTTP 验证入口。配置检查或签发失败时恢复原来的站点集合。
restore_sites() {
    trap - ERR
    unlink "$site" 2>/dev/null || true
    unlink "$hook" 2>/dev/null || true
    nginx -t && systemctl reload nginx
    echo '已撤下新站点。/srv/sidetto 保留供排查。' >&2
}
trap restore_sites ERR
install -m 0644 "$base/ops/http.conf" "$site"
nginx -t
systemctl reload nginx
certbot certonly --webroot -w "$base/acme" --cert-name "$domain" -d "$domain" --non-interactive --keep-until-expiring
install -m 0755 "$base/ops/reload.sh" "$hook"
cat "$base/ops/http.conf" "$base/ops/https.conf" > "$base/ops/site.conf"
install -m 0644 "$base/ops/site.conf" "$site"
nginx -t
systemctl reload nginx
sleep 1
for name in notices updates; do
    curl -fsS --resolve "$domain:443:127.0.0.1" --max-time 6 "https://$domain/v1/$name.json" |
        cmp - "$base/public/v1/$name.json"
done
trap - ERR
echo '两个 HTTPS 入口均与本地签名文件一致。'
