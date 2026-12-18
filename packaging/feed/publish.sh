#!/bin/bash
# 发布一次只替换一个文件。输入来自标准输入，脚本和公钥留在站点公开目录之外。
# 服务器只验签，签名由维护者在本机完成。根目录与历史目录均由 root 管理。
set -euo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
cd /srv/sidetto
case "${1:-}" in
    notices|updates) name=$1 ;;
    *) echo '请输入 notices 或 updates。' >&2; exit 2 ;;
esac
exec 9>ops/publish.lock
flock -n 9
work=$(mktemp -d ops/.check.XXXXXXXX)
trap 'rm -f -- "$work/envelope" "$work/data" "$work/signature"; rmdir -- "$work"' EXIT
head -c 131073 > "$work/envelope"
test "$(stat -c %s "$work/envelope")" -le 131072
jq -se 'length == 1 and (.[0] | keys == ["payload","signature"] and (.payload|type=="string") and (.signature|type=="string"))' "$work/envelope" >/dev/null
jq -r .payload "$work/envelope" | base64 -d > "$work/data"
jq -r .signature "$work/envelope" | base64 -d > "$work/signature"
openssl dgst -sha256 -verify ops/public.pem -signature "$work/signature" \
    -sigopt rsa_padding_mode:pss -sigopt rsa_pss_saltlen:digest "$work/data"
jq -e --arg kind "sidetto/v1/$name" '
    .kind == $kind and (.issued|type=="number") and (.expires|type=="number") and
    .issued <= now and now < .expires and .expires - .issued <= 7776000 and
    (.items|type=="array") and (.items|length) <= (if $kind=="sidetto/v1/notices" then 1 else 2 end)
' "$work/data" >/dev/null

target="public/v1/$name.json"
if [ -f "$target" ]; then
    if cmp -s "$target" "$work/envelope"; then exit 0; fi
    old=$(jq -r .payload "$target" | base64 -d | jq -er .issued)
    test "$(jq -er .issued "$work/data")" -gt "$old"
    install -m 0600 "$target" "archive/$name.previous.json"
fi
# 同一文件系统内原子替换。已打开的请求仍能读完旧文件。
chgrp www-data "$work/envelope"
chmod 0640 "$work/envelope"
mv -T -- "$work/envelope" "$target"
sha256sum "$target"
