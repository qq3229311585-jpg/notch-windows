#!/bin/zsh
# 试一试苹果账户和 App 专用密码能不能连上日历。只读，不改任何东西。
# 密码不显示、不保存、不出现在命令行里。结果（不带账户和密码）写进 out/试密码结果.txt。
cd "${0:A:h}" || exit 1
mkdir -p out; log=out/试密码结果.txt; : > $log
say() { print -r -- "$1"; print -r -- "$1" >> $log }
trim() { local t=$1; t=${t##[[:space:]]#}; t=${t%%[[:space:]]#}; print -r -- "$t" }
setopt extendedglob
print "\n试一下苹果账户能不能连上。\n"
read -r "who?苹果账户（完整的邮箱或手机号），回车： "
read -rs "secret?App 专用密码（贴进去不会显示），回车： "; print "\n"
who=$(trim "$who"); secret=$(trim "$secret")
[[ -z $who || -z $secret ]] && { say "有一个没填，重新来一次。"; exit 1 }
if [[ $who == *@*.* ]]; then say "账户：是邮箱"
elif [[ $who == (+|)[0-9]## ]]; then say "账户：是一串数字（手机号）"
else say "账户：不像完整的邮箱或手机号"; fi
if [[ $secret == [a-z](#c4)-[a-z](#c4)-[a-z](#c4)-[a-z](#c4) ]]; then say "密码：样子对（四组小写字母）"
else say "密码：样子不对，专用密码是 xxxx-xxxx-xxxx-xxxx，这个有 ${#secret} 位"; fi
quote() { local q=${1//\\/\\\\}; print -r -- "${q//\"/\\\"}" }
ask() { # 地址 要什么
  print -r -- "user = \"$(quote "$who"):$(quote "$secret")\"" | curl -sS -K - --basic -m 15 -X PROPFIND -H "Depth: 0" \
    -H "Content-Type: application/xml" --data "<d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop>$2</d:prop></d:propfind>" \
    -w '\n%{http_code}' "$1" 2>/dev/null
}
ok=0
for host in caldav.icloud.com caldav.icloud.com.cn; do
  code=$(ask "https://$host/" "<d:current-user-principal/>" | tail -1)
  case $code in
    207) say "$host：通过，能用"; ok=1; break ;;
    401|403) say "$host：苹果不认这个账户和密码（$code）" ;;
    000) say "$host：没连上网" ;;
    *) say "$host：苹果回了 $code" ;;
  esac
done
unset secret who
(( ok )) && print "\n密码能用。" || print "\n没通过。"
say "完"
