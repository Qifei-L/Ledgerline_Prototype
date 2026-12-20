from __future__ import annotations

import ast
import unittest
from pathlib import Path

MODULES_ROOT = Path(__file__).resolve().parents[1] / "app" / "modules"

# 对齐 Rust 工作区真实 6 层单向依赖白名单（强制有向无环图 DAG）：
#   L1 平台底座（零跨模块出边）：foundation, iam, notifications, gateway, approval
#   L2 核心总账：gl -> {foundation}
#   L3 基础业务底座：bank, tax, assets, inventory (依赖 tax), pricing (依赖 inventory)
#   L4 往来子账与生产/项目：receivables, payables, payment_recon, resources, mfg, projects
#   L5 贸易单据与服务：purchases -> sales -> service
#   L6 跨模块流程编排：flows
ALLOWED_MODULE_DEPS: dict[str, set[str]] = {
    # L1 平台底座
    "foundation": set(),
    "iam": set(),
    "notifications": set(),
    "gateway": set(),
    "approval": set(),
    # L2 核心总账
    "gl": {"foundation"},
    # L3 基础业务底座
    "bank": {"foundation", "gl"},
    "tax": {"foundation", "gl"},
    "assets": {"foundation", "gl"},
    "inventory": {"foundation", "gl", "tax"},
    "pricing": {"foundation", "inventory"},
    # L4 往来子账与生产/项目
    "receivables": {"foundation", "gl", "tax"},
    "payables": {"foundation", "gl", "tax"},
    "payment_recon": {"foundation", "gl", "bank", "tax", "receivables", "payables"},
    "resources": {"foundation", "gl", "receivables"},
    "mfg": {"foundation", "gl", "inventory", "payables", "resources", "tax"},
    "projects": {"foundation", "gl", "inventory", "receivables", "resources"},
    # L5 贸易单据与服务
    "purchases": {"foundation", "gl", "assets", "bank", "inventory", "mfg", "payables", "pricing", "resources", "tax"},
    "sales": {"foundation", "gl", "assets", "bank", "inventory", "mfg", "payables", "pricing", "purchases", "receivables", "resources", "tax"},
    "service": {"foundation", "gl", "inventory", "receivables", "resources", "sales", "tax"},
    "journals": {"foundation", "gl", "bank", "tax", "assets", "payables", "receivables"},
    "reporting": {"foundation", "gl", "bank", "tax", "assets", "inventory", "receivables", "payables"},
    # L6 跨模块流程编排
    "flows": {
        "foundation", "gl", "bank", "tax", "assets", "inventory", "pricing",
        "receivables", "payables", "payment_recon", "resources", "mfg", "projects",
        "purchases", "sales", "service",
    },
}


class ArchitectureBoundariesTest(unittest.TestCase):
    """架构守护测试：
    1. 禁止跨模块绕过公开契约直接导入其他模块的私有 models/内部实现；
    2. 禁止任何模块间循环依赖（强制单向有向无环图 DAG）；
    3. 强制所有模块遵守 6 层依赖白名单（新增模块必须先在白名单登记）。
    """

    def _scan_module_imports(self) -> tuple[list[str], dict[str, set[str]]]:
        private_violations: list[str] = []
        module_dirs = [
            p for p in MODULES_ROOT.iterdir() if p.is_dir() and not p.name.startswith("__")
        ]
        module_names = {p.name for p in module_dirs}
        dep_graph: dict[str, set[str]] = {name: set() for name in module_names}

        for mod_dir in module_dirs:
            own_mod = mod_dir.name
            for py_file in mod_dir.rglob("*.py"):
                tree = ast.parse(py_file.read_text(encoding="utf-8"), filename=str(py_file))
                for node in ast.walk(tree):
                    targets: list[str] = []
                    if isinstance(node, ast.ImportFrom) and node.module:
                        targets.append(node.module)
                    elif isinstance(node, ast.Import):
                        targets.extend(alias.name for alias in node.names)

                    for target in targets:
                        parts = target.split(".")
                        if (
                            len(parts) >= 3
                            and parts[0] == "app"
                            and parts[1] == "modules"
                            and parts[2] in module_names
                            and parts[2] != own_mod
                        ):
                            other_mod = parts[2]
                            dep_graph[own_mod].add(other_mod)
                            if len(parts) >= 4:
                                rel = py_file.relative_to(MODULES_ROOT.parent.parent)
                                private_violations.append(f"{rel}:{node.lineno} 越界导入 {target}")

        return private_violations, dep_graph

    def test_no_cross_module_private_imports(self) -> None:
        violations, _ = self._scan_module_imports()
        self.assertEqual(violations, [], "\n".join(violations))

    def test_no_circular_module_dependencies(self) -> None:
        _, graph = self._scan_module_imports()
        visiting: set[str] = set()
        visited: set[str] = set()
        cycles: list[str] = []

        def dfs(node: str, path: list[str]) -> None:
            visiting.add(node)
            for nxt in sorted(graph.get(node, set())):
                if nxt in visiting:
                    cycles.append(" -> ".join(path + [nxt]))
                elif nxt not in visited:
                    dfs(nxt, path + [nxt])
            visiting.remove(node)
            visited.add(node)

        for mod in sorted(graph.keys()):
            if mod not in visited:
                dfs(mod, [mod])

        self.assertEqual(cycles, [], f"检测到跨模块循环依赖: {cycles}")

    def test_layer_dependency_whitelist(self) -> None:
        _, graph = self._scan_module_imports()
        violations: list[str] = []
        for mod, deps in sorted(graph.items()):
            if mod not in ALLOWED_MODULE_DEPS:
                violations.append(f"模块 '{mod}' 未在 ALLOWED_MODULE_DEPS 分层白名单中登记")
                continue
            disallowed = deps - ALLOWED_MODULE_DEPS[mod]
            if disallowed:
                violations.append(
                    f"模块 '{mod}' 越层依赖了 {sorted(disallowed)}（仅允许 {sorted(ALLOWED_MODULE_DEPS[mod])}）"
                )
        self.assertEqual(violations, [], "\n".join(violations))
