#!/usr/bin/env bash
# aix 的安装脚本(Linux)。
#
# 按顺序做这几件事:
#   1. 读 install.toml(默认在脚本旁边,或 --source 指的地方)
#   2. 拿 aix 的安装包,核对 SHA512(Secure Hash Algorithm,512 位)
#   3. 解压到临时目录,在里面跑一遍 aix version
#   4. 退出码提示可能是 .NET 启动失败时，安装运行时并重试一次 aix version。
#      指定 --sdk 时直接安装包含运行时的 SDK（Software Development Kit）。
#   5. 把 aix 拷进安装目录,把目录加进 PATH
#   6. 带 --sdk 时:给 aix build 要的 .NET SDK 也做一遍同样的检查,第 4 步没装过才装
# 新版 aix 启动验证通过后才替换安装目录。
# 注意：替换前只比对安装目录第一层的名称和文件类型，不检查子目录内容，请勿在安装目录存放业务文件。
# 往系统目录(/usr/share/dotnet 这类)解压 .NET 要 root,脚本到那一步会自己用 sudo,所以脚本本身用
# 普通用户的身份跑就行。只有要装进 root 才写得进去的目录(比如 /opt/aix)时才用 sudo 跑,这时要带 --install-dir。
# 解压进 DOTNET_ROOT 指的、自己写得进去的目录时连 sudo 都不用。
#
# 怎么运行(脚本和 install.toml 要在同一个目录里):
#   bash install.sh
#   bash install.sh --sdk        开发机用:连 aix build 要的 .NET SDK 也装
#   bash install.sh --help       全部选项
#
# 要用的命令:tar、sha512sum(系统一般都有);--source 给的是 http 地址时还要 curl 或 wget。

set -u
# 脚本自己的消息是英文。这一行让系统命令(cp、tar、curl)的报错也是英文,不然跟着系统的语言走。
export LC_ALL=C

say() { echo "aix install: $*"; }
die() { echo "aix install: $*" >&2; exit 1; }

usage() {
    cat <<'EOF'
aix installer for Linux

  install.sh [--source <folder or http address>] [--install-dir <folder>] [--sdk]

  --source      where install.toml and the packages are (default: the folder of this script)
  --install-dir  where to put aix (default: the folder of the aix already on the PATH,
                else ~/.aix)
  --sdk         also install the .NET SDK that aix build needs

An existing --install-dir is replaced only when it holds nothing but aix's own files.
EOF
}

platform_id() {
    local system machine
    system="$(uname -s)"
    machine="$(uname -m)"
    [ "$system" = Linux ] || die "this script is for Linux (this machine reports: $system)"
    case "$machine" in
        x86_64) echo linux-x64 ;;
        aarch64 | arm64) echo linux-arm64 ;;
        *) die "unsupported CPU architecture: $machine" ;;
    esac
}

check_manifest() {
    # 检查清单中是否存在格式错误或重复的键。先去掉 Windows 换行符中的 \r。
    local bad duplicate
    bad="$(tr -d '\r' < "$manifest" | grep -nvE '^[[:space:]]*(#.*)?$' |
        grep -vE '^[0-9]+:[[:space:]]*[A-Za-z0-9_.-]+[[:space:]]*=[[:space:]]*"[^"]*"[[:space:]]*(#.*)?$' | head -n 1)"
    [ -z "$bad" ] || die "install.toml line ${bad%%:*} is not in the form  key = \"value\""
    # 同一个键写了两遍时只有第一行有用,另一行等于没写,所以也报错
    duplicate="$(tr -d '\r' < "$manifest" | sed -nE 's/^[[:space:]]*([A-Za-z0-9_.-]+)[[:space:]]*=.*/\1/p' |
        sort | uniq -d | head -n 1)"
    [ -z "$duplicate" ] || die "install.toml has the key '$duplicate' more than once"
}

manifest_value() {
    # 输出指定键的值，键不存在或值为空时退出。
    # 键名中的点号必须按字面匹配，不能让正则表达式把它当成任意字符。
    local value key="${1//./[.]}"
    value="$(tr -d '\r' < "$manifest" | grep -E "^[[:space:]]*$key[[:space:]]*=" | head -n 1 |
        sed -E 's/^[^=]*=[[:space:]]*"([^"]*)".*$/\1/')"
    [ -n "$value" ] || die "install.toml has no value for '$1'"
    echo "$value"
}

fetch() {
    # 从本地目录或远程地址取得 $1 指定的文件，保存到 $2。
    local rel="$1" dest="$2" url
    if [[ "$source" == http://* || "$source" == https://* ]]; then
        url="$source/$rel"
        say "downloading $url"
        if command -v curl > /dev/null; then curl -fsSL -o "$dest" "$url" || die "download failed: $url"
        elif command -v wget > /dev/null; then wget -q -O "$dest" "$url" || die "download failed: $url"
        else die "neither curl nor wget is installed; one of them is needed to download from $source"
        fi
    else
        [ -f "$source/$rel" ] || die "not found: $source/$rel"
        say "copying $source/$rel"
        cp "$source/$rel" "$dest" || die "copy failed: $source/$rel"
    fi
}

check_hash() {
    # 按清单中的 SHA512 值 $2 校验文件 $1，读取失败或校验不符时退出。
    local actual
    actual="$(sha512sum "$1" | cut -d' ' -f1)"
    [ -n "$actual" ] || die "cannot compute the SHA512 of $1"
    [ "$actual" = "${2,,}" ] || die "$(basename "$1"): SHA512 mismatch. install.toml says $2, the file has $actual"
}

tar_owner() {
    # 以 root 身份解压时输出 --no-same-owner，避免沿用压缩包中记录的用户和组。
    # 普通用户不需要此选项，也能兼容不支持该选项的 tar。
    [ "$(id -u)" = 0 ] && echo --no-same-owner
    return 0
}

unpack_aix() {
    # 按清单中的文件名 $1 判断格式，解压本地安装包 $2，输出唯一的 aix 可执行文件所在目录。
    local found
    case "$1" in
        *.tar.gz | *.tgz) ;;
        *) die "unsupported package type on Linux: $1 (expected .tar.gz)" ;;
    esac
    mkdir -p "$work/new" || die "cannot create $work/new"
    tar -xzf "$2" $(tar_owner) -C "$work/new" || die "unpacking $1 failed"
    found="$(find "$work/new" -type f -name aix)"
    [ "$(printf '%s\n' "$found" | grep -c .)" = 1 ] || die "the aix package must contain exactly one aix executable"
    [ -x "$found" ] || die "aix inside $1 is not executable, so the package is broken"
    dirname "$found"
}

run_aix_version() {
    # 运行 $1 目录下的 aix version 并输出退出码，保留标准输出和错误输出供失败时查看。
    # aix 会扫描当前工作目录，因此从空目录运行，避免其他程序集干扰启动检查。
    local code=0
    mkdir -p "$work/cwd" || die "cannot create $work/cwd"
    (cd "$work/cwd" && "$1/aix" version > "$work/aix.out.txt" 2> "$work/aix.err.txt") || code=$?
    echo "$code"
}

show_output() {
    # $1 = 前缀:把 $1.out.txt、$1.err.txt 缩进两格打到错误输出
    sed 's/^/  /' "$1.out.txt" "$1.err.txt" >&2 2> /dev/null
}

launcher_failed() {
    # 根据退出码判断是否尝试安装 .NET 并重试。
    # 注意：Linux 只保留启动器退出码的低八位。129 及以上也可能是进程被信号终止，不能据此断定缺少运行时。
    [ "$1" -ge 129 ]
}

as_root() {
    # 用管理员身份执行后面的命令:自己就是 root 就直接跑,否则前面加 sudo
    if [ "$(id -u)" = 0 ]; then "$@"; else sudo "$@"; fi
}

find_dotnet_root() {
    # 算出 .NET 该解压到哪个目录,存进 $dotnet_root:必须是 aix 会去找 .NET 的那个目录。
    # aix 找 .NET 的顺序(.NET 源码 fxr_resolver.cpp、pal.unix.cpp、utils.cpp):
    #   1. 环境变量 DOTNET_ROOT_<cpu>、DOTNET_ROOT 指的目录(这个目录要真的存在,不存在时 .NET 当作没设)。
    #      有这样一个变量时只认它。
    #   2. 系统记着 .NET 装在哪个目录的文件:/etc/dotnet/install_location_<cpu> 里写的目录
    #      (cpu 是 x64 或 arm64;没有这个文件才看旧写法的 /etc/dotnet/install_location,文件在但是
    #      空的就直接算没有)
    #   3. 都没有:默认目录 /usr/share/dotnet
    local registered first arch name
    [ -z "$dotnet_root" ] || return 0
    case "$platform" in linux-arm64) arch=ARM64 ;; *) arch=X64 ;; esac
    for name in "DOTNET_ROOT_$arch" DOTNET_ROOT; do
        [ -n "${!name:-}" ] || continue
        # 指的路径不存在时 .NET 当作没设,这里也一样
        [ -e "${!name}" ] || continue
        [ -d "${!name}" ] || die "$name is set to ${!name}, which is not a folder. aix looks for .NET only there and cannot find it. Point $name to a folder, or unset it"
        # 换成绝对路径:写的是相对路径时,这里按脚本所在的当前目录算,别处(比如临时目录里跑着的
        # aix)按的是它自己的当前目录,两边可能不是同一个地方
        dotnet_root="$(cd "${!name}" && pwd)"
        dotnet_root_from_env=1
        return
    done
    dotnet_root=/usr/share/dotnet
    registered="/etc/dotnet/install_location_${arch,,}"
    [ -f "$registered" ] || registered=/etc/dotnet/install_location
    if [ -f "$registered" ]; then
        first=''
        read -r first < "$registered" || true
        if [ -n "$first" ]; then dotnet_root="$first"; fi
    fi
}

install_dotnet() {
    # 按 $1 选择运行时或 SDK，校验安装包后解压到 find_dotnet_root 选定的目录。
    # 目标不可写时需要 root 权限。由环境变量指定安装目录时不创建 /usr/bin/dotnet 链接。
    local kind="$1" rel archive expected needs_root=0
    if [ "$sudo_run" = 1 ]; then
        # sudo 可能未保留原用户的 DOTNET_ROOT，导致安装目录与该用户运行 aix 时查找的目录不同。
        # 无法确认原用户是否设置了此变量，因此只提示，不中止安装。
        say "note: this script runs as root through sudo, so .NET is looked for the way root sees it, not the way $SUDO_USER does. If DOTNET_ROOT is set for $SUDO_USER, aix looks for .NET only in that folder and will not find the one installed here. Then run the script again with that variable on the command line: sudo env DOTNET_ROOT=<folder> bash install.sh --install-dir <install folder>"
    fi
    find_dotnet_root
    if { [ -e "$dotnet_root" ] && [ ! -w "$dotnet_root" ]; } ||
        { [ ! -e "$dotnet_root" ] && [ ! -w "$(dirname "$dotnet_root")" ]; }; then
        needs_root=1
        if [ "$(id -u)" != 0 ] && ! command -v sudo > /dev/null; then
            die "installing .NET into $dotnet_root needs root, and sudo is not installed. Have an administrator install .NET into that folder (or install sudo), then run this script again"
        fi
    fi
    rel="$(manifest_value "dotnet.$kind.$platform.file")" || exit 1
    expected="$(manifest_value "dotnet.$kind.$platform.sha512")" || exit 1
    archive="$work/$(basename "$rel")"
    fetch "$rel" "$archive"
    check_hash "$archive" "$expected"
    say "installing $(basename "$rel") into $dotnet_root"
    if [ "$needs_root" = 1 ]; then
        as_root mkdir -p "$dotnet_root" || die "cannot create $dotnet_root"
        as_root tar -xzf "$archive" --no-same-owner -C "$dotnet_root" || die "unpacking .NET failed"
    else
        mkdir -p "$dotnet_root" || die "cannot create $dotnet_root"
        tar -xzf "$archive" $(tar_owner) -C "$dotnet_root" || die "unpacking .NET failed"
    fi
    # /usr/bin/dotnet 只是为了敲命令方便,aix 找 .NET 不靠它。建不出来就提示怎么改 PATH,不算失败
    if [ "$dotnet_root_from_env" != 1 ] && [ ! -e /usr/bin/dotnet ] && [ ! -L /usr/bin/dotnet ]; then
        if ! as_root ln -s "$dotnet_root/dotnet" /usr/bin/dotnet; then
            say "/usr/bin/dotnet could not be created. To use the dotnet command, add $dotnet_root to the PATH: export PATH=\"$dotnet_root:\$PATH\""
        fi
    fi
}

sdk_usable() {
    # $1 = dotnet 的路径,$2 = SDK 版本号,$3 = 输出文件的名字(不带扩展名,放在 $work 里)。
    # 在一份 global.json 旁边跑 dotnet --version,版本合不合适由 dotnet 自己判,这里不比版本号。能用返回 0。
    [ -n "$1" ] && [ -x "$1" ] || return 1
    mkdir -p "$work/sdk" || die "cannot create $work/sdk"
    printf '{"sdk":{"version":"%s","rollForward":"latestFeature","allowPrerelease":false}}\n' "$2" > "$work/sdk/global.json"
    (cd "$work/sdk" && "$1" --version > "$work/$3.out.txt" 2> "$work/$3.err.txt")
}

process_name() {
    # $1 = /proc/<pid>。comm 里是程序的名字(就是程序文件的名字,最多 15 个字符)
    cat "$1/comm" 2> /dev/null
}

process_state() {
    # $1 = /proc/<pid>。stat 里程序名字后面那个字段是进程的状态:R 在跑、S 睡着、Z 已经退出、
    # 只是还没被父进程收走。读不了就什么都不打印
    local state
    state="$(cat "$1/stat" 2> /dev/null)" || return 0
    # 程序的名字括在括号里,名字里可能有空格和括号,所以从最后一个右括号往后取
    state="${state##*) }"
    echo "${state%% *}"
}

can_see_other_users_processes() {
    # 用进程 1 的可见性估计当前用户能否检查其他用户的进程，不能保证所有进程都可见。
    [ -n "$(process_name /proc/1)" ]
}

assert_aix_not_running() {
    # Linux 上正在运行的程序,它所在的目录挪得动、文件也删得掉。挪了以后那个进程再按路径
    # 加载文件,就会加载到新版本。所以先看 /proc 里有没有程序是从 $1/aix 启动的。
    # 别的用户跑的进程,/proc/<pid>/exe 读不了,看不出它是从哪个目录启动的。名字叫 aix 而又
    # 看不出目录的进程,就当它是这个目录里的:先不换,让人去停掉。
    # exe 指向程序文件。程序跑着的时候那个文件已经被删了的,路径后面多出 " (deleted)"
    local pid target own
    own="$(readlink -f "$1")"
    for pid in /proc/[0-9]*; do
        [ "$(process_name "$pid")" = aix ] || continue
        # 已经退出的进程不再用着这些文件
        [ "$(process_state "$pid")" = Z ] && continue
        target="$(readlink "$pid/exe" 2> /dev/null)"
        if [ -z "$target" ]; then
            die "aix may be running from $1: there is a process named aix whose program file cannot be read, so it is not known which folder it was started from (it may belong to another user). Have its user stop it, or run this script again as root through sudo and pass --install-dir $1"
        fi
        target="$(dirname "${target% (deleted)}")"
        [ "$(readlink -f "$target")" != "$own" ] || die "aix is running from $1. Stop it and run this script again"
    done
    # /proc 挂了 hidepid 时别的用户的进程看不到,上面就什么都没查出来。这里说明一句,不拦着
    if [ "$(id -u)" != 0 ] && ! can_see_other_users_processes; then
        say "the processes of other users cannot be seen from here, so it is not checked whether aix is running from $1"
    fi
}

copy_aix_into_empty_dir() {
    # $1 = 解压出来 aix 所在的目录,$2 = 安装目录(不存在,或者是空的)
    mkdir -p "$2" || die "cannot create $2"
    # 拷了一半失败,就把拷进去的删掉,下次这个目录还是空的
    if ! cp -R "$1/." "$2"; then
        find "$2" -mindepth 1 -delete 2> /dev/null
        die "cannot copy aix to $2"
    fi
}

same_kind() {
    # $1 和 $2 都是文件夹、或者都不是文件夹时返回 0
    if [ -d "$1" ]; then [ -d "$2" ]; else [ ! -d "$2" ]; fi
}

assert_only_aix_files() {
    # 检查安装目录 $2 的每个顶层条目在新包目录 $1 中是否有同名且同为目录或同为非目录的条目。
    # 注意：包含隐藏条目，但不检查子目录内容。只按名称比较会把名为 aix 的业务目录误认成可执行文件。
    # 允许旧目录缺少部分条目，以便重新安装时修复中断的复制。
    local entry name count=0 shown=''
    for entry in "$2"/* "$2"/.[!.]* "$2"/..?*; do
        [ -e "$entry" ] || [ -L "$entry" ] || continue
        name="$(basename "$entry")"
        if [ ! -e "$1/$name" ] || ! same_kind "$entry" "$1/$name"; then
            count=$((count + 1)); [ "$count" -gt 5 ] || shown="${shown:+$shown, }$name"
        fi
    done
    if [ "$count" -gt 0 ]; then
        # 名字最多列 5 个,免得目录里东西很多时刷屏
        [ "$count" -le 5 ] || shown="$shown and $((count - 5)) more"
        die "$2 holds files that are not in the new aix package ($shown), so it may be a folder you work in and it is left as it is. If these are your own files, move them or pass another --install-dir. If they are left over from an older aix, delete them and run this script again"
    fi
}

replace_aix_files() {
    # 将旧目录 $2 改名备份，再从 $1 复制新版；复制失败时尝试恢复旧目录。
    local old="$2.old-$$"
    assert_aix_not_running "$2"
    # 先把旧的挪开:拷贝失败就原样挪回来
    # 上一次跑到一半中断时可能留下同名的旧目录,不清掉这次改名会失败
    [ ! -e "$old" ] || rm -rf "$old"
    # Linux 上目录里有文件正被用着也改得了名,改名失败多半是没有写权限
    mv "$2" "$old" || die "cannot rename $2 to $old. Check the write permission on $(dirname "$2")"
    if ! cp -R "$1/." "$2"; then
        rm -rf "$2"
        if mv "$old" "$2"; then die "copying aix failed, the old version is back in place"; fi
        die "copying aix failed, and the old version could not be put back: it is kept in $old. Move it back to $2 by hand"
    fi
    if ! rm -rf "$old" || [ -e "$old" ]; then
        say "some files in $old could not be deleted; remove that folder later"
        kept_old="$old"
    fi
}

install_files() {
    # 将 $1 安装到 $2。空目录直接复制，非空目录先检查现有文件是否允许替换。
    if [ ! -d "$2" ] || [ -z "$(ls -A "$2")" ]; then copy_aix_into_empty_dir "$1" "$2"; return; fi
    assert_only_aix_files "$1" "$2"
    replace_aix_files "$1" "$2"
}

add_to_path() {
    # 用 sudo 跑的时候不改 PATH:能改的只是 root 的启动文件。只把该加的那一行打出来。
    # 在不在 PATH 上也按 root 的 PATH 算(看到的只有它),所以先看这一条
    if [ "$sudo_run" = 1 ]; then
        say "add this to the shell profile of every user that needs aix: export PATH=\"$1:\$PATH\""
        return
    fi
    case ":$PATH:" in
        *":$1:"*) say "$1 is already on the PATH"; return ;;
    esac
    # 写进现成的启动文件(登录时的 .profile、开新窗口时的 .bashrc),已经在里面的不重复加。
    # 两个文件都没有就只提示手动执行。
    local line="export PATH=\"$1:\$PATH\"" file added=0
    for file in "$HOME/.profile" "$HOME/.bashrc"; do
        [ -f "$file" ] || continue
        grep -qF "$line" "$file" && continue
        printf '\n# added by the aix installer\n%s\n' "$line" >> "$file" && added=1
    done
    export PATH="$1:$PATH"
    if [ "$added" = 1 ]; then
        say "added $1 to the PATH in your shell profile. Open a new terminal, then run: aix version"
    else
        say "add this to your shell profile to use aix in new terminals: $line"
    fi
}

report_leftovers() {
    # 报告安装目录旁残留的旧版本备份，跳过本次已报告的目录。
    # 仅凭目录名无法确认内容，不能在这里自动删除。
    local entry
    for entry in "$1".old-*; do
        [ -d "$entry" ] || continue
        [ "$entry" != "$kept_old" ] || continue
        case "${entry##*.old-}" in '' | *[!0-9]*) continue ;; esac
        say "$entry looks like an old copy of the aix install folder left behind by an earlier run; if you did not put it there yourself, it can be deleted"
    done
}

source=''
install_dir=''
sdk=0
sdk_installed=0 # 带 --sdk 时,aix 起不来那一步已经装过 SDK 包
help=0
sudo_run=0 # 用 sudo 跑、并且带了 --install-dir:装完不改 PATH
kept_old='' # 这次替换安装目录时没删掉的旧目录(前面已经提示过,最后不再重复提)
while [ $# -gt 0 ]; do
    case "$1" in
        # 选项的值是空串也按没给值处理:--install-dir "" 本来等于没指定目录,不该装到别的地方去
        --source) { [ $# -ge 2 ] && [ -n "$2" ]; } || die "--source needs a folder or an http address"; source="$2"; shift 2 ;;
        --install-dir) { [ $# -ge 2 ] && [ -n "$2" ]; } || die "--install-dir needs a folder"; install_dir="$2"; shift 2 ;;
        --sdk) sdk=1; shift ;;
        --help | -h) help=1; shift ;;
        *) die "unknown argument: $1 (see --help)" ;;
    esac
done
if [ "$help" = 1 ]; then usage; exit 0; fi

# 通过 sudo 运行时必须明确指定安装目录，否则默认位置和 PATH 都属于 root 而不是原用户。
# 普通用户安装到自己的目录时无需 sudo；向系统目录解压 .NET 时才会请求提权。
if [ "$(id -u)" = 0 ] && [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
    if [ -n "$install_dir" ]; then sudo_run=1
    else die "this script is run as root through sudo. Without --install-dir, aix would go into the default folder of root, not of $SUDO_USER, and the PATH entry would be added for root only. Run it as $SUDO_USER; the script uses sudo by itself when it needs root. To install into a folder that only root can write, like /opt/aix, run it with sudo and pass that folder with --install-dir"; fi
fi

# die 在 $(...) 里只会结束那个取值的子进程,脚本会接着往下跑,最后报一个不相干的错。
# 所以下面几处取值后面都跟着 exit:取不到,就带着已经打出来的那一行退出。
platform="$(platform_id)" || exit 1
dotnet_root=''
dotnet_root_from_env=0
command -v sha512sum > /dev/null || die "sha512sum is needed to check the packages (it is part of coreutils)"
command -v tar > /dev/null || die "tar is needed to unpack the packages"

# 默认按脚本自己所在的目录找 install.toml 和安装包,不写死内网地址
[ -n "$source" ] || source="$(cd "$(dirname "$0")" && pwd)"
source="${source%/}"
if [ -z "$install_dir" ]; then
    # 已经在 PATH 里的 aix 原地换新
    existing="$(command -v aix || true)"
    if [ -n "$existing" ] && [ -f "$(dirname "$existing")/aix" ]; then
        install_dir="$(cd "$(dirname "$existing")" && pwd)"
    else
        install_dir="$HOME/.aix"
    fi
fi
case "$install_dir" in
    /*) ;;
    *) install_dir="$(pwd)/$install_dir" ;;
esac
install_dir="${install_dir%/}"
[ -n "$install_dir" ] || die "--install-dir cannot be the root folder"

work="$(mktemp -d)" || die "cannot create a temporary folder"
trap 'rm -rf "$work"' EXIT
manifest="$work/install.toml"
if [[ "$source" == http://* || "$source" == https://* ]]; then
    fetch install.toml "$manifest"
else
    manifest="$source/install.toml"
    [ -f "$manifest" ] || die "not found: $manifest"
fi
check_manifest

aix_file="$(manifest_value "aix.$platform.file")" || exit 1
aix_sha="$(manifest_value "aix.$platform.sha512")" || exit 1
aix_package="$work/$(basename "$aix_file")"
fetch "$aix_file" "$aix_package"
check_hash "$aix_package" "$aix_sha"
app_dir="$(unpack_aix "$aix_file" "$aix_package")" || exit 1

code="$(run_aix_version "$app_dir")" || exit 1
if launcher_failed "$code"; then
    show_output "$work/aix"
    # 带 --sdk 时直接装 SDK 包:里面已经含运行时,先装运行时包等于同一样东西装两遍
    if [ "$sdk" = 1 ]; then install_dotnet sdk; sdk_installed=1
    else install_dotnet runtime; fi
    code="$(run_aix_version "$app_dir")" || exit 1
    if [ "$code" != 0 ]; then show_output "$work/aix"; die "aix still cannot start after installing .NET (exit code $code)"; fi
elif [ "$code" = 126 ] || [ "$code" = 127 ]; then
    # 退出码 126 和 127 通常表示系统无法执行或找到程序，例如目录禁止执行或缺少系统加载器。
    show_output "$work/aix"
    die "aix could not be started at all (exit code $code). 127: something aix needs to start is missing on this machine, for example the system libraries it was built for. 126: $work is not allowed to run programs (noexec), or the package does not fit this machine's CPU. For noexec, run this script again with TMPDIR set to another folder"
elif [ "$code" != 0 ]; then
    show_output "$work/aix"
    die "aix itself failed with exit code $code. This is not a .NET problem"
fi

install_files "$app_dir" "$install_dir"
add_to_path "$install_dir"
# 版本号取"整行只是一个版本号"的那一行(里面要有数字),万一 aix 先打印了别的
aix_version="$(sed -nE '/^[[:space:]]*[0-9A-Za-z.+-]*[0-9][0-9A-Za-z.+-]*[[:space:]]*$/{p;q}' "$work/aix.out.txt" | tr -d '[:space:]')"
if [ -n "$aix_version" ]; then say "aix $aix_version is installed in $install_dir"; else say "aix is installed in $install_dir"; fi
report_leftovers "$install_dir"

if [ "$sdk" = 1 ]; then
    # 先问 PATH 里的 dotnet:aix build 用的就是它。它不行、而且前面没装过 SDK 包,才装;装完再问一遍它。
    # 还是不行,才去看刚装进去的那份。
    sdk_version="$(manifest_value "dotnet.sdk.$platform.version")" || exit 1
    dotnet="$(command -v dotnet || true)"
    sdk_usable "$dotnet" "$sdk_version" dotnet-path && sdk_ok=1 || sdk_ok=0
    if [ "$sdk_ok" = 0 ] && [ "$sdk_installed" != 1 ]; then
        install_dotnet sdk
        dotnet="$(command -v dotnet || true)"
        sdk_usable "$dotnet" "$sdk_version" dotnet-path && sdk_ok=1 || sdk_ok=0
    fi
    if [ "$sdk_ok" = 1 ]; then
        say "the .NET SDK $(head -n 1 "$work/dotnet-path.out.txt") is available"
    elif ! sdk_usable "$dotnet_root/dotnet" "$sdk_version" dotnet-installed; then
        show_output "$work/dotnet-installed"
        die "the .NET SDK is still not usable after installing it"
    elif [ -n "$dotnet" ]; then
        show_output "$work/dotnet-path"
        die "the .NET SDK was installed into $dotnet_root, but the dotnet command on the PATH is $dotnet and it cannot build aix. Put $dotnet_root before it on the PATH"
    else
        say "the .NET SDK $(head -n 1 "$work/dotnet-installed.out.txt") is installed in $dotnet_root. To use the dotnet command, add that folder to the PATH: export PATH=\"$dotnet_root:\$PATH\""
    fi
fi
