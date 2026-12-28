"""Checks the running test deployment from outside, through the website's address. See docs/TESTING.md.

python tests/e2e/run.py            All workflows. Adds users, documents and incidents to the test deployment.
python tests/e2e/run.py restarted  After the containers were recreated: is the data of the last run still there?
"""

import json
import subprocess
import sys
import time
import uuid
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "ai-service"), str(ROOT / "ai-service" / "tests")]
from test_documents import make_pdf  # noqa: E402

ENV = dict(line.split("=", 1) for line in (Path(__file__).parent / "e2e.env").read_text().splitlines() if "=" in line and line[0] != "#")
# Not "localhost": Windows tries IPv6 first, which takes two seconds for each connection.
SITE = f"http://127.0.0.1:{ENV['CLIENT_PORT']}"
QDRANT = f"http://127.0.0.1:{ENV['QDRANT_HTTP_PORT']}"
STAND_IN = "http://127.0.0.1:8301"
PASSWORD = "E2e-Only-User-1!"
STATE = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(__file__).parent / "last-run.json"
DATABASE_CATEGORY = "10000000-0000-0000-0000-000000000002"
DOCUMENTS, CHATS = "/api/knowledge/documents", "/api/ai/conversations"
KNOWN_ERROR, IN_PROGRESS = 2, 2
MANAGERS_ONLY, ALL_STAFF = 0, 1
failures: list[str] = []


def check(name: str, passed: bool, detail: object = "") -> None:
    print(f"  {'ok  ' if passed else 'FAIL'} {name}" + ("" if passed else f": {detail}"))
    if not passed:
        failures.append(name)


def docker(*arguments: str) -> str:
    result = subprocess.run(["docker", *arguments], capture_output=True, text=True, encoding="utf-8", errors="replace")
    if result.returncode:
        raise RuntimeError(result.stdout + result.stderr)
    return result.stdout + result.stderr


def sql(query: str) -> str:
    return docker("exec", "resolveit-e2e-sqlserver-1", "/opt/mssql-tools18/bin/sqlcmd", "-C", "-b", "-I", "-S", "localhost", "-U", "sa",
                  "-P", ENV["MSSQL_SA_PASSWORD"], "-d", "RsolveIT_DB_2", "-h", "-1", "-W", "-s", "|", "-Q", "SET NOCOUNT ON; " + query).strip()


def points(document_id: str) -> int:
    headers = {"api-key": ENV["QDRANT_API_KEY"]}
    names = [item["name"] for item in httpx.get(f"{QDRANT}/collections", headers=headers).json()["result"]["collections"]]
    wanted = {"filter": {"must": [{"key": "document_id", "match": {"value": document_id}}]}, "exact": True}
    return sum(httpx.post(f"{QDRANT}/collections/{name}/points/count", headers=headers, json=wanted).json()["result"]["count"] for name in names)


def login(email: str, password: str) -> httpx.Client:
    response = httpx.post(f"{SITE}/api/auth/login", json={"email": email, "password": password}, timeout=30)
    assert response.status_code == 200, response.text
    # The cookie is for HTTPS only. Browsers make an exception for localhost, httpx does not.
    cookie = "; ".join(item.split(";")[0] for item in response.headers.get_list("set-cookie"))
    return httpx.Client(base_url=SITE, headers={"Cookie": cookie, "X-Requested-With": "XMLHttpRequest"}, timeout=120)


def until(condition, seconds: int = 60):
    end = time.monotonic() + seconds
    while not (result := condition()) and time.monotonic() < end:
        time.sleep(1)
    return result


def ok(response: httpx.Response) -> dict:
    assert response.is_success, f"{response.request.method} {response.request.url}: {response.status_code} {response.text}"
    return response.json() if response.content else {}


def ask(client: httpx.Client, question: str, notes: bool = False) -> dict:
    return ok(client.post("/api/ai/ask", json={"question": question, "includeWorkNotes": notes}))


def source_ids(answer: dict) -> set[str]:
    return {item["sourceId"] for item in answer["sources"]}


def main() -> None:
    admin = login("admin@resolveit.local", ENV["RESOLVEIT_ADMIN_PASSWORD"])
    teams = ok(admin.get("/api/teams"))
    teams = {item["name"]: item["id"] for item in (teams if isinstance(teams, list) else teams["items"])}
    run = uuid.uuid4().hex[:6]

    def user(name: str, role: str, team: str | None = None) -> tuple[str, str, httpx.Client]:
        email = f"{name.lower()}-{run}@test.local"
        created = ok(admin.post("/api/users", json={
            "displayName": f"{name} {run}", "email": email, "role": role, "department": "Operations",
            "teamId": teams[team] if team else None, "onboardingMethod": "temporaryPassword", "activateImmediately": True}))
        first = login(email, created["temporaryPassword"])
        ok(first.post("/api/auth/change-password", json={"currentPassword": created["temporaryPassword"], "newPassword": PASSWORD}))
        client = login(email, PASSWORD)
        return ok(client.get("/api/auth/me"))["id"], email, client

    _, engineer_email, engineer_a = user("Dana", "Support Engineer", "Database Support")
    _, _, engineer_b = user("Alex", "Support Engineer", "Application Support")
    _, employee_email, employee = user("Emil", "Employee")
    manager_id, _, manager = user("Mara", "IncidentManager")
    ok(admin.put(f"/api/teams/{teams['Database Support']}", json={
        "name": "Database Support", "description": "Databases", "teamLeadUserId": manager_id, "isActive": True}))
    anonymous = httpx.Client(base_url=SITE, headers={"X-Requested-With": "XMLHttpRequest"}, timeout=30)

    print("1. Knowledge ingestion")
    word = f"Zephyr{run}"

    def upload(title: str, access: str, pages: list[str]) -> str:
        return ok(admin.post(DOCUMENTS, data={"title": title, "categoryId": DATABASE_CATEGORY, "accessLevel": access},
                             files={"file": ("guide.pdf", make_pdf(pages))}))["id"]

    def details(document_id: str) -> dict:
        return ok(admin.get(f"{DOCUMENTS}/{document_id}"))

    def approve(document_id: str) -> None:
        for status in ("PendingApproval", "Approved"):
            ok(admin.patch(f"{DOCUMENTS}/{document_id}/status", json={"status": ["Draft", "PendingApproval", "Approved"].index(status)}))

    fake = admin.post(DOCUMENTS, data={"title": "Not a PDF", "categoryId": DATABASE_CATEGORY, "accessLevel": "AllEmployees"},
                      files={"file": ("fake.pdf", b"MZ this is a program")})
    check("a file that is not a PDF is rejected", fake.status_code == 400, fake.status_code)
    public_question = f"How do I connect the {word} remote tunnel client?"
    public = upload(f"{word} remote tunnel guide", "AllEmployees",
                    [f"Connect the {word} remote tunnel client with your company account.", f"Restart the {word} gateway if the tunnel drops."])
    staff_question = f"How do we repair the {word} cluster witness disk?"
    staff = upload(f"{word} cluster repair", "StaffOnly", [f"Repair the {word} cluster witness disk before the nodes restart."])
    done = until(lambda: all(details(item)["document"]["indexingStatus"] == "Indexed" for item in (public, staff)))
    stored = details(public)
    chunks = ok(admin.get(f"{DOCUMENTS}/{public}/chunks"))
    chunks = chunks if isinstance(chunks, list) else chunks["items"]
    check("text is extracted, split and embedded", bool(done) and stored["pageCount"] == 2 and
          stored["chunkCount"] == stored["embeddedChunkCount"] == len(chunks) > 0 and all(item["isEmbedded"] for item in chunks), stored)
    check("every section is a point in Qdrant", points(public) == len(chunks), points(public))
    row = sql(f"SELECT FileName,PageCount,(SELECT COUNT(*) FROM DocumentChunks WHERE DocumentId=d.Id) FROM KnowledgeDocuments d WHERE Id='{public}'")
    check("metadata is in SQL Server", row == f"guide.pdf|2|{len(chunks)}", row)
    check("nobody but administrators sees it before approval",
          all(item.get(f"{DOCUMENTS}/{public}/file").status_code == 404 and public not in item.get(DOCUMENTS).text and
              public not in source_ids(ask(item, public_question)) for item in (engineer_a, manager, employee)))
    approve(public)
    approve(staff)
    for name, client in (("employee", employee), ("engineer", engineer_a), ("manager", manager)):
        def finds() -> bool:
            found = ok(client.post("/api/knowledge/search", json={"query": public_question}))
            return public in {item["documentId"] for item in (found if isinstance(found, list) else found["items"])}

        # The index learns of an approval within a few seconds. An approval that is withdrawn counts at once.
        check(f"after approval the {name} finds and opens it", until(finds, 30) and
              client.get(f"{DOCUMENTS}/{public}/file").content[:4] == b"%PDF")

    print("2. Knowledge Assistant")
    chat = ok(engineer_a.post(CHATS, json={"question": staff_question, "includeWorkNotes": False}))
    reply = chat["messages"][1]["answer"]
    cited = [item for item in reply["sources"] if item["sourceId"] == staff]
    check("staff get an answer that cites the staff document", reply["answered"] and bool(cited) and "[1]" in reply["answer"], reply)
    check("the quote is exact text of the document", bool(cited) and cited[0]["quotes"][0] in f"Repair the {word} cluster witness disk before the nodes restart.")
    reply = ask(employee, staff_question)
    check("an employee gets nothing from it", staff not in source_ids(reply) and "witness" not in json.dumps(reply["sources"]), reply)
    check("an employee cannot open it", employee.get(f"{DOCUMENTS}/{staff}/file").status_code == 404)
    reply = ask(employee, public_question)
    check("an employee gets an answer from the approved document", reply["answered"] and public in source_ids(reply), reply)
    reply = ask(engineer_a, "Which bakery sells croissants near Lisbon harbour?")
    check("no answer without evidence", not reply["answered"] and not reply["sources"], reply)

    print("3. Historical incidents")
    index = until(lambda: (state := ok(admin.get("/api/ai/index")))["eligible"] == state["indexed"] >= 60 and state)
    check("finished incidents are indexed", bool(index) and not index["failed"], ok(admin.get("/api/ai/index")))
    check("synthetic incidents are marked", sql("SELECT COUNT(*) FROM Incidents WHERE IsDemoData=1 AND TicketNumber LIKE 'DEMO-%'") == "60" and
          sql("SELECT COUNT(*) FROM Incidents WHERE IsDemoData=1 AND TicketNumber NOT LIKE 'DEMO-%' OR IsDemoData=0 AND TicketNumber LIKE 'DEMO-%'") == "0")

    def incident(client: httpx.Client, title: str, description: str, team: str | None) -> str:
        created = ok(client.post("/api/incidents", json={"title": title, "description": description, "category": "Database", "priority": 2,
                                                         "teamId": None, "application": "Payroll Portal"}))["id"]
        if team:
            ok(admin.patch(f"/api/incidents/{created}/assign", json={"teamId": teams[team]}))
        return created

    new = incident(employee, "Payroll Portal cannot connect to its database", "The portal shows a database connection error since this morning.", "Database Support")
    similar = ok(engineer_a.get(f"/api/incidents/{new}/similar"))["items"]
    check("similar incidents are found", len(similar) > 0)
    check("all belong to the engineer's team", {item["teamName"] for item in similar} == {"Database Support"}, similar)
    check("demo incidents are marked in the result", all(item["isDemoData"] == item["ticketNumber"].startswith("DEMO-") for item in similar))
    check("the other team cannot open or compare it", [engineer_b.get(f"/api/incidents/{new}{path}").status_code
                                                      for path in ("", "/similar", "/investigations/latest")] == [403] * 3)

    print("4. Work notes")
    secrets = ["Falcon2026", "k3y-e2e-777", "dbS3cret88", "jane.roe@example.com", "98765 43210"]
    for note in ("Password is Falcon2026! and api_key=k3y-e2e-777", "Server=db;User Id=app;Password=dbS3cret88;Encrypt=True",
                 "Caller: jane.roe@example.com, +91 98765 43210", f"Marker{run} checked the listener of the instance"):
        ok(engineer_a.post(f"/api/incidents/{new}/comments", json={"body": note, "isInternal": True}))
    before = ok(engineer_a.get(f"/api/incidents/{new}"))
    response = engineer_a.post(f"/api/incidents/{new}/investigations")
    report = ok(response)["report"]
    correlation = response.headers["x-correlation-id"]
    check("the report lists incidents of the own team", len(report["similarIncidents"]) > 0 and engineer_a.get(
        f"/api/incidents/{report['similarIncidents'][0]['id']}").status_code == 200)
    check("the incident was not changed", ok(engineer_a.get(f"/api/incidents/{new}")) == before)
    check("the investigation is audited", sql(f"SELECT COUNT(*) FROM AuditLogs WHERE CorrelationId='{correlation}' AND Outcome='Allowed'") == "1" and
          sql(f"SELECT COUNT(*) FROM AuditLogs WHERE CorrelationId='{correlation}' AND Action LIKE 'Work notes%'") != "0")
    ask(engineer_a, "What did we check on the listener of the Payroll Portal instance?", notes=True)
    sent = "\n".join(httpx.get(f"{STAND_IN}/seen").json())
    check("harmless notes were sent, so the next check means something", f"Marker{run}" in sent)
    audit = sql("SELECT CONCAT(Action,' ',Details) FROM AuditLogs")
    logs = docker("logs", "resolveit-e2e-api-1") + docker("logs", "resolveit-e2e-ai-service-1")
    for place, text in (("OpenAI", sent), ("audit history", audit), ("logs", logs), ("the report", json.dumps(report))):
        check(f"no secret reached {place}", not [item for item in secrets if item in text], [item for item in secrets if item in text])
    own = employee.get(f"/api/incidents/{new}")
    check("the employee sees the own ticket without notes", own.status_code == 200 and f"Marker{run}" not in own.text and not own.json()["comments"])
    check("the employee cannot investigate", employee.post(f"/api/incidents/{new}/investigations").status_code == 403)
    reply = ask(employee, "What did we check on the listener of the Payroll Portal instance?")
    check("the employee may not ask for notes", employee.post(
        "/api/ai/ask", json={"question": "What is in the work notes?", "includeWorkNotes": True}).status_code == 403)
    check("the employee gets no note or incident in an answer", {item["type"] for item in reply["sources"]} <= {"Document"} and f"Marker{run}" not in json.dumps(reply))

    print("5. Cross-team knowledge")
    topic = f"Ledger{run} export hangs on snapshot locks"
    private = incident(admin, topic, f"Private{run}: the export of the ledger hangs at the warehouse.", "Database Support")
    ok(engineer_a.post(f"/api/incidents/{private}/comments", json={"body": f"Private{run} note about the customer", "isInternal": True}))
    ok(engineer_a.post(f"/api/incidents/{private}/claim"))  # Only the assigned engineer may resolve an incident.
    ok(engineer_a.patch(f"/api/incidents/{private}/status", json={"status": IN_PROGRESS}))
    ok(engineer_a.post(f"/api/incidents/{private}/resolve", json={"resolutionSummary": f"Private{run} fix: the snapshot was rebuilt.", "rootCause": "Snapshot locks"}))
    question = f"Why does the {topic}?"
    check("team A finds its resolved incident", bool(until(lambda: private in source_ids(ask(engineer_a, question)), 40)))

    def other_team() -> dict:
        return ask(engineer_b, question, notes=True)

    check("team B does not", private not in source_ids(other_team()))
    problem = ok(manager.post("/api/problems", json={"title": topic, "description": f"The Ledger{run} export hangs when a snapshot holds locks.",
                                                     "rootCause": "Snapshot locks", "workaround": "Pause the snapshot job.", "status": KNOWN_ERROR}))["id"]
    check("team B does not get the problem before approval", problem not in source_ids(other_team()))
    ok(admin.put(f"/api/problems/{problem}/sharing", json={"approved": True, "sharing": MANAGERS_ONLY}))
    check("a manager gets it when shared with managers", bool(until(lambda: problem in source_ids(ask(manager, question)), 40)))
    check("team B still does not", problem not in source_ids(other_team()))
    ok(admin.put(f"/api/problems/{problem}/sharing", json={"approved": True, "sharing": ALL_STAFF}))
    check("team B gets it when shared with all staff", bool(until(lambda: problem in source_ids(other_team()), 20)))
    reply = other_team()
    check("team B gets no private incident or note", private not in source_ids(reply) and f"Private{run}" not in json.dumps(reply))
    check("team B cannot open the incident", engineer_b.get(f"/api/incidents/{private}").status_code == 403 and private not in engineer_b.get("/api/incidents?pageSize=100").text)
    check("an employee does not get the problem", problem not in source_ids(ask(employee, question)))

    print("6. Roles")
    everyone = {"admin", "manager", "engineer", "employee"}
    staff_roles, leaders = everyone - {"employee"}, {"admin", "manager"}
    clients = {"admin": admin, "manager": manager, "engineer": engineer_a, "employee": employee}
    # POST and PUT send an empty body, so an allowed request fails its validation and changes nothing.
    rules = [("GET", "/api/incidents", everyone), ("GET", f"/api/incidents/{new}", everyone), ("GET", "/api/dashboard/summary", everyone),
             ("GET", "/api/dashboard/admin-summary", {"admin"}), ("GET", "/api/dashboard/manager-summary", {"manager"}),
             ("GET", "/api/dashboard/engineer-summary", {"engineer"}), ("GET", "/api/reports/summary", everyone), ("GET", "/api/sla/policies", everyone),
             ("POST", "/api/sla/policies", {"admin"}), ("GET", "/api/sla/overview", everyone), ("GET", "/api/sla/breaches", everyone), ("GET", "/api/sla/monitor", everyone), ("GET", "/api/teams", staff_roles), ("POST", "/api/teams", {"admin"}),
             ("GET", "/api/users", leaders), ("POST", "/api/users", {"admin"}), ("GET", "/api/problems", leaders), ("POST", "/api/problems", leaders),
             ("GET", "/api/changes", leaders), ("POST", "/api/changes", leaders), ("POST", "/api/categories", {"admin"}),
             ("GET", "/api/engineer/tasks", {"engineer"}), ("GET", "/api/notifications", everyone), ("GET", "/api/audit-logs", {"admin"}),
             ("GET", DOCUMENTS, everyone), ("POST", DOCUMENTS, {"admin"}), ("GET", f"{DOCUMENTS}/{public}/chunks", {"admin"}),
             ("GET", f"/api/incidents/{new}/similar", staff_roles), ("GET", f"/api/incidents/{new}/investigations/latest", staff_roles),
             ("GET", "/api/ai/intelligence", staff_roles), ("GET", CHATS, everyone), ("GET", "/api/ai/monitoring", {"admin"}),
             ("GET", "/api/ai/index", {"admin"}), ("GET", "/api/ai/status", {"admin"})]
    wrong = []
    for method, path, allowed in rules:
        for role, client in clients.items():
            status = client.request(method, path, json={} if method != "GET" else None).status_code
            if status >= 500 or (status == 403) == (role in allowed):
                wrong.append((method, path, role, status))
        status = anonymous.request(method, path, json={} if method != "GET" else None).status_code
        if status != 401:
            wrong.append((method, path, "anonymous", status))
    check(f"{len(rules)} endpoints with 4 roles and without sign-in", not wrong, wrong)
    check("nobody else opens a conversation, not even an administrator", {item.get(f"{CHATS}/{chat['id']}").status_code
                                                                      for item in (admin, manager, engineer_b, employee)} == {404})

    print("7. Deployment")
    page = httpx.get(f"{SITE}/incidents")
    check("a page can be reloaded", page.status_code == 200 and '<div id="root">' in page.text)
    check("health is public", httpx.get(f"{SITE}/health/ready").text == "Healthy")
    check("Swagger is off", httpx.get(f"http://127.0.0.1:{ENV['API_PORT']}/swagger/index.html").status_code in (401, 404))
    check("the AI service is connected", ok(admin.get("/api/ai/status"))["available"], admin.get("/api/ai/status").text)
    ports = docker("ps", "--filter", "name=resolveit-e2e", "--format", "{{.Ports}}")
    check("all ports are local", "0.0.0.0" not in ports and "[::]:" not in ports, ports)
    check("the containers are healthy", docker("ps", "--filter", "name=resolveit-e2e", "--format", "{{.Status}}").count("(healthy)") == 5)
    check("no error in the logs", "[ERR]" not in logs and '"level": "error"' not in logs, [line for line in logs.splitlines() if "[ERR]" in line][:3])
    STATE.write_text(json.dumps({"engineer": engineer_email, "employee": employee_email, "password": PASSWORD, "chat": chat["id"], "incident": new,
                                 "document": public, "question": public_question, "points": len(chunks)}))


def restarted() -> None:
    state = json.loads(STATE.read_text())
    print("After recreating the containers")
    engineer = login(state["engineer"], state["password"])
    check("the document file is there", engineer.get(f"{DOCUMENTS}/{state['document']}/file").content[:4] == b"%PDF")
    check("the vectors are there", points(state["document"]) == state["points"])
    check("the conversation is there", engineer.get(f"{CHATS}/{state['chat']}").status_code == 200)
    check("the investigation is there", engineer.get(f"/api/incidents/{state['incident']}/investigations/latest").status_code == 200)
    check("a new question is answered", state["document"] in source_ids(ask(engineer, state["question"])))


restarted() if sys.argv[1:2] == ["restarted"] else main()
print(f"\n{'FAILED: ' + str(len(failures)) if failures else 'All checks passed.'}")
sys.exit(bool(failures))
