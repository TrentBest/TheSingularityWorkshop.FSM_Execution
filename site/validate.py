from html.parser import HTMLParser
from pathlib import Path
import subprocess
import tempfile

page = Path("site/index.html").read_text(encoding="utf-8")

class Audit(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids = set()
        self.duplicates = []
        self.anchors = []
        self.inline_scripts = []
        self.in_script = False
        self.script_parts = []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        element_id = attrs.get("id")
        if element_id:
            if element_id in self.ids:
                self.duplicates.append(element_id)
            self.ids.add(element_id)
        href = attrs.get("href", "")
        if href.startswith("#"):
            self.anchors.append(href[1:])
        if tag == "script" and not attrs.get("src"):
            self.in_script = True
            self.script_parts = []

    def handle_data(self, data):
        if self.in_script:
            self.script_parts.append(data)

    def handle_endtag(self, tag):
        if tag == "script" and self.in_script:
            self.inline_scripts.append("".join(self.script_parts))
            self.in_script = False

audit = Audit()
audit.feed(page)
assert not audit.duplicates, f"Duplicate HTML ids: {audit.duplicates}"
assert 'class="skip-link" href="#home"' in page, "Keyboard users need a skip link to the main panel"
missing = sorted(set(audit.anchors) - audit.ids)
assert not missing, f"Broken in-page links: {missing}"
for required in ("architecture", "lifecycle", "proof", "handoff", "evidence", "approvals", "boundaries"):
    assert required in audit.ids, f"Missing required section: {required}"
assert "documented Execution–CiAi contract, not a live integration" in page
assert "No live dispatch" in page
assert "A composed assembly is not an executable-work contract." in page
assert "typed work adapter pending" in page
assert "ciai.workflow-evidence.v1" in page
assert "contractVersion: 1" in page
assert "ciai.test-results.v1" in page
assert "data-execution-approval-host=\"enabled\"" in page
assert "No approval API is contacted." in page
assert 'document.documentElement.dataset.executionApprovalHost==="enabled"' in page
assert "IMicroBundlePreparable" in page
assert "IMicroBundleProviderResolver" in page
assert "Composition-time provider resolution is not runtime provider dispatch" in page
assert "MicroBundleDomain #20" in page
assert 'id="taskLifecycleLab"' in page, "The governed-task lifecycle simulator must be present"
assert "every later task event invalidates earlier capabilities" in page, "Task capabilities must be fenced by every lifecycle event"
assert "ReviewReady is a handoff-only phase" in page and "CreateDraftPullRequest" in page, "ReviewReady must be restricted to draft-PR handoff"
for action in ("claim", "investigate", "implement", "validate", "success", "repair", "block", "code-red", "approve", "expire", "reclaim", "handoff", "stop", "fail", "host-stop", "host-fail", "reset"):
    assert f'data-task-action="{action}"' in page, f"Missing task-lifecycle action: {action}"
assert 'CodeRed:["Investigating","Blocked","Stopped","Failed"]' in page, "The simulated CODE RED recovery edge must remain visible and guarded"
assert "taskLeaseExists&&!taskLeaseActive" in page, "Expired-lease reclaim must require an existing lease"
assert "this is an audit event, not an FSM state transition." in page, "Claimed-to-Claimed reclaim must remain an audit event"
assert "Synthetic teaching model only." in page, "The browser task lab must not imply live host authorization"
assert "taskLeaseExists=false;taskLeaseActive=false;taskTransition(\"Blocked\"" in page, "Blocked evidence decisions must release the agent lease in the lab"
assert '"host-stop":taskState==="Blocked"&&!taskLeaseExists' in page and '"host-fail":taskState==="Blocked"&&!taskLeaseExists' in page, "Host terminal actions must be available only for lease-free Blocked tasks"
assert 'taskTransition("Stopped","Synthetic Host action:' in page and 'taskTransition("Failed","Synthetic Host action:' in page, "Host terminal actions must be visibly attributed to Host"
home_start = page.index('<section class="wrap hero active" id="home"')
home_end = page.index("</section>", home_start)
home = page[home_start:home_end]
for status_label in ("VERIFIED · WORKFLOW + TASK STATE", "SYNTHETIC · BROWSER LAB", "PENDING · COMPOSED RUNTIME"):
    assert status_label in home, f"Missing first-viewport status: {status_label}"
assert audit.inline_scripts, "No inline interaction script found"

with tempfile.NamedTemporaryFile("w", suffix=".js", encoding="utf-8") as script:
    script.write("".join(audit.inline_scripts))
    script.flush()
    subprocess.run(["node", "--check", script.name], check=True)

print(f"PASS: {len(audit.ids)} unique ids; {len(audit.anchors)} in-page links; {len(audit.inline_scripts)} inline script(s) parse.")

assert 'id="home"' in page and "activatePanel" in page, "The visitor experience must use a fixed-stage panel navigator"
assert "build.json" in page, "The visitor experience must expose artifact provenance"
assert "actions/workflows/execution-fsm-api-probe.yml?query=branch%3Adevelopment" in page, "Runtime proof must lead to current development workflow history"
assert "49143540848" not in page and "6ea3b7636271f875ca938701b056db1f65df6c44" not in page, "Stale runtime proof provenance must not be presented as current"

assert "exact head SHA" in page and "evidence artifacts" in page, "Runtime proof must explain per-run provenance"

assert "Latest exact-head proof #839" in page, "The Control Deck must expose its latest exact-head runtime proof"
assert "62f8e581a3a838de24bc6f41420ca6f7b62cf25e" in page, "The exact proof source SHA must be visible"
assert "A real FSM_API handle owns each production workflow run and governed task state." in page, "The arrival must explain both FSM_API-backed lifecycles"
