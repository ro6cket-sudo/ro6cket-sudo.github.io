const get = id => document.getElementById(id);
const registryTitle = get("registry-title");
const tbody = get("tickets-tbody");
const resultCount = get("result-count");
const searchInput = get("search-input");
const filters = {
    status: get("status-filter"),
    priority: get("priority-filter"),
    assignee: get("assignee-filter")
};
const empty = document.querySelector(".tickets-empty");
const content = document.querySelector("main");
const createButton = get("open-create-ticket");
const createForm = get("create-ticket-form");
const createDialog = get("create-ticket-dialog");
const takeTicket = createCommandSender();

let project;
let roles = [];
let tickets = [];
let refreshNumber = 0;
let searchTimer;

bindDialog(createDialog, createButton, [get("close-create-ticket"), get("cancel-create-ticket")]);
createForm.elements.namedItem("attachments").accept = ATTACHMENT_ACCEPT;
createButton.addEventListener("click", () => {
    const version = createForm.elements.namedItem("discoveryVersion");
    if (!version.value) version.value = project.softwareVersion;
});

function ticketsRoute() {
    return "/projects/" + encodeURIComponent(project.id) + "/tickets";
}

function renderAssigneeOptions(members) {
    const assignee = filters.assignee;
    assignee.replaceChildren(new Option("Исполнитель: Все", ""), new Option("Не назначен", "unassigned"));
    for (const member of members.filter(item => item.roles.includes("Developer"))) {
        assignee.append(new Option(member.fullName + " (@" + member.username + ")", member.userId));
    }
}

function renderTickets(hasFilters) {
    const noTickets = !tickets.length && !hasFilters;
    content.classList.toggle("registry-empty", noTickets);
    empty.hidden = !noTickets;
    resultCount.textContent = "Показано " + tickets.length + " тикетов";

    if (!tickets.length) {
        tbody.innerHTML = noTickets ? "" :
            '<tr><td colspan="7" class="response-status">Тикеты по выбранным фильтрам не найдены.</td></tr>';
        return;
    }

    tbody.innerHTML = tickets.map((ticket, index) => {
        const rowClass = index % 2 === 1 ? "record alternate" : "record";
        const cardHref = "SCREEN_TICKET_CARD.html?ticketId=" + encodeURIComponent(ticket.id) +
            "&projectId=" + encodeURIComponent(project.id);
        const takeButton = roles.includes("Developer") && !ticket.assigneeId && ticket.status === "New"
            ? '<button class="button row-button" type="button" data-take-id="' + escapeHtml(ticket.id) + '">Взять в работу</button>'
            : "";
        return '<tr class="' + rowClass + '">' +
            '<td class="cell number-cell"><b>#BUG-' + escapeHtml(ticket.ticketNumber) + '</b></td>' +
            '<td class="cell"><strong class="row-title">' + escapeHtml(ticket.title) + '</strong>' +
            '<small class="row-subtitle">Версия: ' + escapeHtml(ticket.discoveryVersion) + '</small></td>' +
            '<td class="cell"><span class="badge">' + escapeHtml(STATUS_LABELS[ticket.status] || ticket.status) + '</span></td>' +
            '<td class="cell">' + escapeHtml(ticket.priority) + '</td>' +
            '<td class="cell">' + escapeHtml(ticket.assigneeName || "Не назначен") + '</td>' +
            '<td class="cell">' + escapeHtml(formatDate(ticket.deadline)) + '</td>' +
            '<td class="cell"><div class="row-actions">' + takeButton +
            '<a class="button row-button dark" href="' + cardHref + '">Открыть →</a></div></td></tr>';
    }).join("");
}

function showListError(error) {
    content.classList.remove("registry-empty");
    empty.hidden = true;
    tbody.innerHTML = '<tr><td colspan="7" class="response-status">' + escapeHtml(error.message) + '</td></tr>';
    resultCount.textContent = "";
}

async function fetchTickets() {
    clearTimeout(searchTimer);
    const request = ++refreshNumber;
    const params = new URLSearchParams();
    for (const [parameter, control] of Object.entries(filters)) {
        if (control.value) params.set(parameter, control.value);
    }
    const search = searchInput.value.trim();
    if (search) params.set("q", search);

    try {
        const result = await apiRequest(ticketsRoute() + (params.size ? "?" + params : ""));
        if (request !== refreshNumber) return;
        tickets = result;
        renderTickets(params.size > 0);
    } catch (error) {
        if (request === refreshNumber) showListError(error);
    }
}

for (const filter of Object.values(filters)) {
    filter.addEventListener("change", () => {
        if (project) fetchTickets();
    });
}
searchInput.addEventListener("input", () => {
    if (!project) return;
    clearTimeout(searchTimer);
    refreshNumber++;
    searchTimer = setTimeout(fetchTickets, 200);
});

tbody.addEventListener("click", async event => {
    const button = event.target.closest("button[data-take-id]");
    if (!button) return;
    const ticket = tickets.find(item => item.id === button.dataset.takeId);
    if (!ticket) return;
    button.disabled = true;
    try {
        await takeTicket("/tickets/" + encodeURIComponent(ticket.id) + "/take", "POST", { version: ticket.version });
        await fetchTickets();
    } catch (error) {
        alert(error.message);
        if (error.status === 409) await fetchTickets();
    } finally {
        button.disabled = false;
    }
});

bindCommandForm(createForm, async (data, send) => {
    await send(ticketsRoute(), "POST", {
        title: data.get("title").trim(),
        reproductionSteps: data.get("reproductionSteps").trim(),
        actual: data.get("actual").trim(),
        expected: data.get("expected").trim(),
        priority: data.get("priority"),
        discoveryVersion: data.get("discoveryVersion").trim() || null,
        deadline: data.get("deadline") || null,
        files: await encodeFiles(data.getAll("attachments"))
    });
    createForm.reset();
    createDialog.close();
    for (const filter of Object.values(filters)) filter.value = "";
    searchInput.value = "";
    await fetchTickets();
});

async function init() {
    try {
        const user = await loadCurrentUser();
        const projectId = getQueryParam("projectId") || (await apiRequest("/projects"))[0]?.id;
        if (!projectId) {
            showListError(new Error("Проект не найден. Создайте проект на главном экране."));
            return;
        }
        const path = "/projects/" + encodeURIComponent(projectId);
        const [details, members] = await Promise.all([apiRequest(path), apiRequest(path + "/members")]);
        project = details;
        roles = members.find(member => member.userId === user.id)?.roles || [];
        registryTitle.textContent = "Реестр тикетов проекта: " + project.name;
        get("window-title").textContent = registryTitle.textContent;
        const query = "?projectId=" + encodeURIComponent(project.id);
        get("nav-registry").href = "SCREEN_TICKET_REGISTRY.html" + query;
        get("nav-settings-from-registry").href = "SCREEN_PROJECT_SETTINGS.html" + query;
        createButton.hidden = !roles.includes("Tester");
        renderAssigneeOptions(members);
        await fetchTickets();
    } catch (error) {
        showListError(error);
    } finally {
        if (getAuthSession()) content.hidden = false;
    }
}

init();
