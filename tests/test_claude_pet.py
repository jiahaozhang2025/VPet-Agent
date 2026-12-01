import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from uuid import uuid4

import claude_pet as pet


class ClaudeSessionTests(unittest.TestCase):
    def test_registry_states_and_closed_processes(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            for pid, status in [(1, "busy"), (2, "idle"), (3, "requires_action"), (4, "busy")]:
                (root/f"{pid}.json").write_text(json.dumps(dict(pid=pid, status=status,
                    kind="interactive", sessionId=str(uuid4()))))
            (root/"private.key").write_bytes(b"not a session record")
            with patch.object(pet, "process_matches", side_effect=lambda pid, _: pid != 4):
                states = {r["Pid"]: r["State"] for r in pet.records(root)}
            self.assertEqual(states, {1: "Working", 2: "Idle", 3: "Waiting"})

    def test_desktop_metadata_matches_current_cli_session(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            desktop, session = "local_"+str(uuid4()), str(uuid4())
            record = root/"claude-code-sessions/a/b"/(desktop+".json")
            record.parent.mkdir(parents=True)
            record.write_text(json.dumps(dict(cliSessionId=session, title="Test session",
                sshRemoteProcessId="worker", sshReattach={"state":"adoptable"})))
            index = pet.DesktopIndex([root])
            self.assertIsNone(index.lookup(desktop, str(uuid4())))
            self.assertEqual(index.lookup(desktop, session)[0], (False, "Test session", True))

    def test_process_identity_uses_creation_time(self):
        self.assertTrue(pet.process_matches(os.getpid(), None))
        if os.name == "nt" or pet.sys.platform.startswith("linux"):
            self.assertFalse(pet.process_matches(os.getpid(), "1"))


if __name__ == "__main__":
    unittest.main()
