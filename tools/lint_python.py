#!/usr/bin/env python3
"""Zero-dependency static linter for embedded Blender Python scripts in Modular Render.

Checks every target .py file for:
  - Syntax validity (compile + AST parse)
  - No tab indentation or trailing whitespace
  - No bare `except:` clauses
  - No unused imports
  - No undefined local/module name references (catches NameError bugs statically)
  - Optional `ruff check` pass when ruff is available on PATH
"""

from __future__ import annotations

import ast
import builtins
import pathlib
import shutil
import subprocess
import sys

DEFAULT_TARGETS = (
    "src/ModularRender.Core/Export/BlenderScripts",
)

BUILTIN_NAMES = set(dir(builtins)) | {"__file__", "__name__", "__doc__", "__package__"}


def _collect_target_names(node: ast.AST, out: set[str]) -> None:
    if isinstance(node, ast.Name):
        out.add(node.id)
    elif isinstance(node, (ast.Tuple, ast.List)):
        for elt in node.elts:
            _collect_target_names(elt, out)
    elif isinstance(node, ast.Starred):
        _collect_target_names(node.value, out)


class ScopeLintVisitor(ast.NodeVisitor):
    """Performs scope-aware undefined-name, bare-except, and unused-import checks."""

    def __init__(self, path: pathlib.Path) -> None:
        self.path = path
        self.errors: list[str] = []
        self.scopes: list[set[str]] = [set(BUILTIN_NAMES)]
        self.imports: list[tuple[int, str]] = []
        self.used_names: set[str] = set()

    def _define(self, name: str) -> None:
        self.scopes[-1].add(name)

    def _is_defined(self, name: str) -> bool:
        return any(name in scope for scope in reversed(self.scopes))

    def _precollect_defs(self, stmts: list[ast.stmt]) -> None:
        """Collect module/function-level definitions so forward references resolve."""
        for stmt in stmts:
            if isinstance(stmt, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
                self._define(stmt.name)
            elif isinstance(stmt, ast.Import):
                for alias in stmt.names:
                    bound = alias.asname or alias.name.split(".")[0]
                    self._define(bound)
            elif isinstance(stmt, ast.ImportFrom):
                for alias in stmt.names:
                    if alias.name != "*":
                        self._define(alias.asname or alias.name)
            elif isinstance(stmt, ast.Assign):
                for target in stmt.targets:
                    _collect_target_names(target, self.scopes[-1])
            elif isinstance(stmt, ast.AnnAssign) and stmt.target is not None:
                _collect_target_names(stmt.target, self.scopes[-1])
            elif isinstance(stmt, (ast.If, ast.Try, ast.With, ast.For, ast.While)):
                for attr in ("body", "orelse", "finalbody"):
                    sub = getattr(stmt, attr, None)
                    if isinstance(sub, list):
                        self._precollect_defs(sub)
                if isinstance(stmt, ast.Try):
                    for handler in stmt.handlers:
                        if handler.name:
                            self._define(handler.name)
                        self._precollect_defs(handler.body)
                if isinstance(stmt, ast.For):
                    _collect_target_names(stmt.target, self.scopes[-1])
                if isinstance(stmt, ast.With):
                    for item in stmt.items:
                        if item.optional_vars is not None:
                            _collect_target_names(item.optional_vars, self.scopes[-1])

    def visit_Module(self, node: ast.Module) -> None:
        self._precollect_defs(node.body)
        for stmt in node.body:
            self.visit(stmt)
        for lineno, name in self.imports:
            if name not in self.used_names:
                self.errors.append(f"{self.path}:{lineno}: unused import '{name}'")

    def visit_Import(self, node: ast.Import) -> None:
        for alias in node.names:
            bound = alias.asname or alias.name.split(".")[0]
            self._define(bound)
            self.imports.append((node.lineno, bound))

    def visit_ImportFrom(self, node: ast.ImportFrom) -> None:
        if node.module == "__future__":
            return
        for alias in node.names:
            if alias.name == "*":
                continue
            bound = alias.asname or alias.name
            self._define(bound)
            self.imports.append((node.lineno, bound))

    def visit_FunctionDef(self, node: ast.FunctionDef) -> None:
        self._define(node.name)
        for dec in node.decorator_list:
            self.visit(dec)
        for default in node.args.defaults:
            self.visit(default)
        for kw_default in node.args.kw_defaults:
            if kw_default is not None:
                self.visit(kw_default)
        if node.returns is not None:
            self.visit(node.returns)
        all_args = (
            list(node.args.posonlyargs)
            + list(node.args.args)
            + list(node.args.kwonlyargs)
        )
        if node.args.vararg is not None:
            all_args.append(node.args.vararg)
        if node.args.kwarg is not None:
            all_args.append(node.args.kwarg)
        for arg in all_args:
            if arg.annotation is not None:
                self.visit(arg.annotation)

        fn_scope: set[str] = {arg.arg for arg in all_args}
        self.scopes.append(fn_scope)
        self._precollect_defs(node.body)
        for stmt in node.body:
            self.visit(stmt)
        self.scopes.pop()

    def visit_AsyncFunctionDef(self, node: ast.AsyncFunctionDef) -> None:
        self.visit_FunctionDef(node)  # type: ignore[arg-type]

    def visit_Lambda(self, node: ast.Lambda) -> None:
        all_args = (
            list(node.args.posonlyargs)
            + list(node.args.args)
            + list(node.args.kwonlyargs)
        )
        if node.args.vararg is not None:
            all_args.append(node.args.vararg)
        if node.args.kwarg is not None:
            all_args.append(node.args.kwarg)
        for default in node.args.defaults:
            self.visit(default)
        self.scopes.append({arg.arg for arg in all_args})
        self.visit(node.body)
        self.scopes.pop()

    def visit_ExceptHandler(self, node: ast.ExceptHandler) -> None:
        if node.type is None:
            self.errors.append(f"{self.path}:{node.lineno}: bare 'except:' clause is forbidden")
        else:
            self.visit(node.type)
        if node.name:
            self._define(node.name)
        for stmt in node.body:
            self.visit(stmt)

    def _visit_comprehension(
        self,
        generators: list[ast.comprehension],
        *exprs: ast.AST,
    ) -> None:
        self.scopes.append(set())
        for gen in generators:
            self.visit(gen.iter)
            _collect_target_names(gen.target, self.scopes[-1])
            for if_clause in gen.ifs:
                self.visit(if_clause)
        for expr in exprs:
            self.visit(expr)
        self.scopes.pop()

    def visit_ListComp(self, node: ast.ListComp) -> None:
        self._visit_comprehension(node.generators, node.elt)

    def visit_SetComp(self, node: ast.SetComp) -> None:
        self._visit_comprehension(node.generators, node.elt)

    def visit_GeneratorExp(self, node: ast.GeneratorExp) -> None:
        self._visit_comprehension(node.generators, node.elt)

    def visit_DictComp(self, node: ast.DictComp) -> None:
        self._visit_comprehension(node.generators, node.key, node.value)

    def visit_Name(self, node: ast.Name) -> None:
        if isinstance(node.ctx, ast.Load):
            self.used_names.add(node.id)
            if not self._is_defined(node.id):
                self.errors.append(
                    f"{self.path}:{node.lineno}: undefined name '{node.id}'"
                )
        elif isinstance(node.ctx, (ast.Store, ast.Del)):
            self._define(node.id)


def lint_file(path: pathlib.Path) -> list[str]:
    errors: list[str] = []
    source = path.read_text(encoding="utf-8")

    if not source.endswith("\n"):
        errors.append(f"{path}: missing trailing newline")

    for lineno, line in enumerate(source.splitlines(), start=1):
        if "\t" in line:
            errors.append(f"{path}:{lineno}: tab character found; use spaces")
        if line.rstrip(" ") != line:
            errors.append(f"{path}:{lineno}: trailing whitespace")

    try:
        compile(source, str(path), "exec")
        tree = ast.parse(source, filename=str(path))
    except SyntaxError as exc:
        errors.append(f"{path}:{exc.lineno}: syntax error: {exc.msg}")
        return errors

    visitor = ScopeLintVisitor(path)
    visitor.visit(tree)
    errors.extend(visitor.errors)
    return errors


def collect_python_files(args: list[str]) -> list[pathlib.Path]:
    raw_targets = args or list(DEFAULT_TARGETS)
    files: list[pathlib.Path] = []
    for raw in raw_targets:
        target = pathlib.Path(raw)
        if target.is_file() and target.suffix == ".py":
            files.append(target)
        elif target.is_dir():
            files.extend(sorted(target.rglob("*.py")))
        else:
            raise FileNotFoundError(f"Lint target not found: {raw}")
    return files


def main(argv: list[str]) -> int:
    files = collect_python_files(argv)
    if not files:
        print("No Python files found to lint.", file=sys.stderr)
        return 1

    all_errors: list[str] = []
    for py_file in files:
        all_errors.extend(lint_file(py_file))

    ruff_path = shutil.which("ruff")
    if ruff_path:
        proc = subprocess.run(
            [ruff_path, "check", *(str(p) for p in files)],
            capture_output=True,
            text=True,
            check=False,
        )
        if proc.returncode != 0:
            if proc.stdout.strip():
                all_errors.append(proc.stdout.strip())
            if proc.stderr.strip():
                all_errors.append(proc.stderr.strip())

    if all_errors:
        for err in all_errors:
            print(err, file=sys.stderr)
        return 1

    print(f"Python lint passed for {len(files)} file(s).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
