#!/bin/bash
# 用 Test-ProjectFeed.ps1 -ExportFixtures 导出的临时公钥和样本验收 Linux 发布流程。
# 在独立临时目录运行，跳过正式站点的切换目录和属组设置，无需管理员权限。
set -euo pipefail
base=$(dirname "$(realpath "$0")")
samples=$(realpath "${1:?请指定测试样本目录}")
for file in "$base"/*.sh; do bash -n "$file"; done
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
cd "$work"
mkdir -p ops archive public/v1 public/v2/manifests
cp "$samples/public.pem" ops/
publish() {
    bash <(sed -e '/^export PATH=/d' -e '/^cd \/srv\/sidetto$/d' -e '/^chgrp www-data /d' "$base/publish.sh") "$1" < "$samples/$2.json"
}
reject() {
    if publish "$1" "$2" >/dev/null 2>&1; then
        echo "错误接受了 $1 $2" >&2
        exit 1
    fi
}
publish updates updates
publish notices notices
publish compatibility compatibility
publish manifest install-manifest
publish manifest install-manifest
reject manifest rebuilt
reject compatibility notices
reject updates compatibility
publish compatibility withdraw
reject compatibility compatibility
cmp "$samples/updates.json" public/v1/updates.json
cmp "$samples/notices.json" public/v1/notices.json
cmp "$samples/install-manifest.json" public/v2/manifests/0.3.0.json
cmp "$samples/compatibility.json" archive/compatibility.previous.json
cmp "$samples/withdraw.json" public/v2/compatibility.json
echo '通过新旧清单验签、撤回、旧规则回放和同版本文件清单覆盖检查。'

# 只检查配置语法。测试证书、日志和临时目录都放在本轮目录里，不启动服务。
if command -v nginx >/dev/null; then
    openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=localhost \
        -keyout privkey.pem -out fullchain.pem 2>/dev/null
    {
        echo 'pid nginx.pid; error_log stderr; events {} http {'
        echo 'access_log off; client_body_temp_path body; proxy_temp_path proxy; fastcgi_temp_path fastcgi; uwsgi_temp_path uwsgi; scgi_temp_path scgi;'
        sed -e "s|/etc/letsencrypt/live/sidetto.scumaker.com|$work|g; s|/srv/sidetto|$work|g" \
            -e 's/listen 80;/listen 127.0.0.1:18080;/; s/listen 443 /listen 127.0.0.1:18443 /' \
            -e 's/\[::\]:80;/[::1]:18080;/; s/\[::\]:443 /[::1]:18443 /' "$base/http.conf" "$base/https.conf"
        echo '}'
    } > nginx.conf
    nginx -t -p "$work" -c "$work/nginx.conf" -e stderr
fi
