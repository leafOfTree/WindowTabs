import contextlib
import io
import json
import pathlib
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
import main as flow


class FlowSettingsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = pathlib.Path(directory.name)
        module_path = patch.object(flow, "__file__", str(self.directory / "main.py"))
        module_path.start()
        self.addCleanup(module_path.stop)

    def invoke(self, request):
        output = io.StringIO()
        with patch.object(sys, "argv", ["main.py", json.dumps(request)]):
            with contextlib.redirect_stdout(output):
                flow.main()
        return json.loads(output.getvalue()) if output.getvalue() else None

    def test_flow_settings_survive_separate_result_actions(self):
        exe = r"C:\Portable Apps\WindowTabs.exe"
        (self.directory / "settings.json").write_text(
            json.dumps({"executable_path": "old.exe", "command_delay_ms": 50}),
            encoding="utf-8",
        )
        with (
            patch.object(flow.wt_client, "find_executable", return_value=exe) as find,
            patch.object(flow.wt_client, "list_workspaces", return_value=["项目 A"]) as workspaces,
            patch.object(flow.wt_client, "list_commands", return_value=[("next-tab", "Next tab")]) as commands,
            patch.object(flow.wt_client, "restore_workspace") as restore,
            patch.object(flow.wt_client, "run_command") as run,
        ):
            result = self.invoke({
                "method": "query",
                "parameters": ["a"],
                "settings": {"executable_path": exe, "command_delay_ms": "350"},
            })["result"]
            actions = {row["JsonRPCAction"]["method"]: row["JsonRPCAction"] for row in result}
            self.assertEqual(actions["restore_workspace"]["parameters"], ["项目 A", exe])
            self.invoke(actions["restore_workspace"])
            self.invoke(actions["run_command"])
            find.assert_called_once_with(exe)
            workspaces.assert_called_once_with(exe)
            commands.assert_called_once_with(exe)
            restore.assert_called_once_with(exe, "项目 A")
            run.assert_called_once_with(exe, "next-tab", "", 350)

    def test_legacy_action_keeps_local_settings(self):
        (self.directory / "settings.json").write_text(
            json.dumps({"executable_path": "local.exe", "command_delay_ms": 0}),
            encoding="utf-8",
        )
        with (
            patch.object(flow.wt_client, "find_executable", return_value="local.exe") as find,
            patch.object(flow.wt_client, "run_command") as run,
        ):
            self.invoke({"method": "run_command", "parameters": ["next-tab", ""]})
            find.assert_called_once_with("local.exe")
            run.assert_called_once_with("local.exe", "next-tab", "", 0)

    def test_invalid_flow_delay_uses_default(self):
        with (
            patch.object(flow.wt_client, "find_executable", return_value=None) as find,
            patch.object(flow.wt_client, "list_workspaces", return_value=[]),
            patch.object(flow.wt_client, "list_commands", return_value=[("next-tab", "Next tab")]),
            patch.object(flow.wt_client, "run_command") as run,
        ):
            result = self.invoke({
                "method": "query",
                "parameters": ["cmd next-tab"],
                "settings": {"executable_path": None, "command_delay_ms": "invalid"},
            })["result"]
            self.invoke(result[0]["JsonRPCAction"])
            find.assert_called_once_with("")
            run.assert_called_once_with(None, "next-tab", "", 120)


if __name__ == "__main__":
    unittest.main()
