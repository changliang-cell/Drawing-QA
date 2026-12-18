#!/usr/bin/env bash
set -euo pipefail

TARGET=""
PROJECT_PATH=""
FORCE=0
DRY_RUN=0

usage() {
  cat <<'EOF'
用法: ./install-macos-linux.sh --target <模式> [--project-path <路徑>] [--force] [--dry-run]

支援模式 (--target):
  antigravity-plugin  安裝至 ~/.gemini/config/plugins/drawing-audit-rules/ (含規則與技能)
  antigravity-skill   安裝至 ~/.gemini/config/skills/drawing-audit-suite/
  claude              安裝至 ~/.claude/skills/drawing-audit-suite/
  codex               安裝至 ~/.codex/skills/drawing-audit-suite/
  project             安裝至 <ProjectPath>/.agents/skills/drawing-audit-suite/ (不覆蓋既有 AGENTS.md，除非加 --force)
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --target)
      TARGET="${2:-}"
      shift 2
      ;;
    --project-path)
      PROJECT_PATH="${2:-}"
      shift 2
      ;;
    --force)
      FORCE=1
      shift
      ;;
    --dry-run)
      DRY_RUN=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "未知參數: $1" >&2
      usage
      exit 1
      ;;
  esac
done

if [[ -z "$TARGET" ]]; then
  echo "錯誤: 必須指定 --target" >&2
  usage
  exit 1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PACKAGE_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
SKILL_SRC="$PACKAGE_ROOT/skills/drawing-audit-suite"

if [[ ! -d "$SKILL_SRC" ]]; then
  echo "找不到技能資料夾: $SKILL_SRC" >&2
  exit 1
fi

copy_tree_safe() {
  local src="$1"
  local dst="$2"
  if [[ "$DRY_RUN" -eq 1 ]]; then
    echo "[DryRun] 將複製資料夾: $src -> $dst"
    return
  fi
  rm -rf "$dst"
  mkdir -p "$(dirname "$dst")"
  cp -R "$src" "$dst"
  echo "[OK] 已安裝: $dst"
}

copy_file_safe() {
  local src="$1"
  local dst="$2"
  if [[ -e "$dst" && "$FORCE" -ne 1 ]]; then
    echo "[SKIP] 目標已存在且未指定 --force，保留現有檔案: $dst"
    return
  fi
  if [[ "$DRY_RUN" -eq 1 ]]; then
    echo "[DryRun] 將複製檔案: $src -> $dst"
    return
  fi
  mkdir -p "$(dirname "$dst")"
  cp "$src" "$dst"
  echo "[OK] 已寫入: $dst"
}

case "$TARGET" in
  antigravity-plugin)
    DEST="$HOME/.gemini/config/plugins/drawing-audit-rules"
    if [[ "$DRY_RUN" -eq 1 ]]; then
      echo "[DryRun] 將安裝完整 Plugin 套件至: $DEST"
    else
      rm -rf "$DEST"
      mkdir -p "$DEST"
      for item in plugin.json AGENTS.md GEMINI.md CLAUDE.md README.md rules skills; do
        if [[ -e "$PACKAGE_ROOT/$item" ]]; then
          cp -R "$PACKAGE_ROOT/$item" "$DEST/$item"
        fi
      done
      echo "[OK] 已安裝 Antigravity Plugin: $DEST"
    fi
    ;;
  antigravity-skill)
    copy_tree_safe "$SKILL_SRC" "$HOME/.gemini/config/skills/drawing-audit-suite"
    ;;
  claude)
    copy_tree_safe "$SKILL_SRC" "$HOME/.claude/skills/drawing-audit-suite"
    ;;
  codex)
    copy_tree_safe "$SKILL_SRC" "$HOME/.codex/skills/drawing-audit-suite"
    ;;
  project)
    if [[ -z "$PROJECT_PATH" ]]; then
      echo "錯誤: --target project 時必須提供 --project-path" >&2
      exit 1
    fi
    PROJ_ROOT="$(cd "$PROJECT_PATH" && pwd)"
    copy_tree_safe "$SKILL_SRC" "$PROJ_ROOT/.agents/skills/drawing-audit-suite"
    copy_file_safe "$PACKAGE_ROOT/AGENTS.md" "$PROJ_ROOT/AGENTS.md"
    ;;
  *)
    echo "不支援的目標模式: $TARGET" >&2
    usage
    exit 1
    ;;
esac

echo ""
echo "完成。若欲驗證規則檔格式，請執行："
echo "  node \"$PACKAGE_ROOT/skills/drawing-audit-suite/scripts/validate-rules.mjs\""
