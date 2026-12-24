#!/usr/bin/env sh
# SessionStart hook: ensure RTK (Rust Token Killer) is installed, at a pinned and verified version.
#
# Cloud / web Claude Code sessions run in ephemeral containers that are reclaimed between sessions,
# so the rtk binary does not persist. This script (re)installs it at the start of every session.
#
# Supply chain (spec 022 FR-F7): it never pipes remote content into a shell. It downloads one
# release archive for RTK_VERSION, checks its SHA-256 against the value pinned in this file (not
# against a checksum file fetched from the same place), and installs only on an exact match. On any
# mismatch or error it installs nothing. That is the fail-closed part: the session itself still
# starts (exit 0), and the PreToolUse hook then runs Bash commands unproxied.
#
# To advance the pin: pick a release, copy the four archive lines for the targets below from its
# checksums.txt (https://github.com/rtk-ai/rtk/releases/download/v<version>/checksums.txt), update
# RTK_VERSION, and run `bash scripts/tests/agent-tooling.test.sh`. This file is a guarded path, so
# the change gets the independent review in .routines/merge-policy.md.
#
# Test hooks: RTK_INSTALL_DIR overrides the install directory, RTK_BASE_URL the download origin
# (a file:// URL in scripts/tests/agent-tooling.test.sh), RTK_EXPECTED_SHA256 the pinned digest.
set -u

RTK_VERSION="1.4.0"
RTK_BASE_URL="${RTK_BASE_URL:-https://github.com/rtk-ai/rtk/releases/download}"
INSTALL_DIR="${RTK_INSTALL_DIR:-${HOME}/.local/bin}"
RTK_BIN="${INSTALL_DIR}/rtk"

log() { echo "$*" >&2; }  # SessionStart stdout is added to the model context; keep it clean.

pinned_sha256() {
  case "$1" in
    rtk-x86_64-unknown-linux-musl.tar.gz)  echo de84bd34266d0bcf78b7a33c94e603611ad29df3eacf8cc24cec411466d141c9 ;;
    rtk-aarch64-unknown-linux-musl.tar.gz) echo ecea6d948997175637c118f5a083353276cd7f5e9e83b14bf687083121473167 ;;
    rtk-x86_64-apple-darwin.tar.gz)        echo f80213989170874ca32b41a719eeebd8060ed4ce625db27204714f1efdaccb62 ;;
    rtk-aarch64-apple-darwin.tar.gz)       echo fc29c0490326f1a165283f5cab5a33f41849f13f1b1aec9f163dcab4715c7044 ;;
    *) echo "" ;;
  esac
}

# Already at the pinned version? Nothing to do. Any other version is replaced.
if [ -x "$RTK_BIN" ] && [ "$("$RTK_BIN" --version 2>/dev/null)" = "rtk ${RTK_VERSION}" ]; then
  exit 0
fi

case "$(uname -s)-$(uname -m)" in
  Linux-x86_64)                 TARGET="x86_64-unknown-linux-musl" ;;
  Linux-aarch64|Linux-arm64)    TARGET="aarch64-unknown-linux-musl" ;;
  Darwin-x86_64)                TARGET="x86_64-apple-darwin" ;;
  Darwin-arm64|Darwin-aarch64)  TARGET="aarch64-apple-darwin" ;;
  *) log "RTK install skipped (unsupported platform $(uname -s)-$(uname -m)); Bash commands run unproxied."; exit 0 ;;
esac

ASSET="rtk-${TARGET}.tar.gz"
EXPECTED="${RTK_EXPECTED_SHA256:-$(pinned_sha256 "$ASSET")}"
if [ -z "$EXPECTED" ]; then
  log "RTK install refused: no pinned checksum for ${ASSET}."
  exit 0
fi

sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | awk '{print $1}'
  elif command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1" | awk '{print $1}'
  else echo ""
  fi
}

TMP="$(mktemp -d 2>/dev/null)" || { log "RTK install skipped (no temp dir)."; exit 0; }
trap 'rm -rf "$TMP"' EXIT

if ! curl -fsSL --proto '=https,file' "${RTK_BASE_URL}/v${RTK_VERSION}/${ASSET}" -o "$TMP/$ASSET"; then
  log "RTK install skipped (could not download ${ASSET}); Bash commands run unproxied this session."
  exit 0
fi

ACTUAL="$(sha256_of "$TMP/$ASSET")"
if [ -z "$ACTUAL" ] || [ "$ACTUAL" != "$EXPECTED" ]; then
  log "RTK install refused: checksum mismatch for ${ASSET} (expected ${EXPECTED}, got ${ACTUAL:-none}). Nothing installed."
  exit 0
fi

if ! tar -xzf "$TMP/$ASSET" -C "$TMP" 2>/dev/null; then
  log "RTK install refused: could not unpack ${ASSET}."
  exit 0
fi
NEW_BIN="$(find "$TMP" -type f -name rtk 2>/dev/null | head -n 1)"
if [ -z "$NEW_BIN" ]; then
  log "RTK install refused: no rtk binary in ${ASSET}."
  exit 0
fi

if mkdir -p "$INSTALL_DIR" && cp "$NEW_BIN" "$RTK_BIN.new" && chmod 0755 "$RTK_BIN.new" \
  && mv -f "$RTK_BIN.new" "$RTK_BIN"; then
  log "RTK ${RTK_VERSION} installed (sha256 verified)."
else
  rm -f "$RTK_BIN.new"
  log "RTK install skipped (could not write ${RTK_BIN})."
fi
exit 0
