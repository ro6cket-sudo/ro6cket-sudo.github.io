const windowTitleEl = document.getElementById("window-title");
const settingsTitleEl = document.getElementById("settings-title");
const navSettingsEl = document.getElementById("nav-settings");
const navRegistryEl = document.getElementById("nav-registry");

const projectNameEl = document.getElementById("project-name");
const projectVersionEl = document.getElementById("project-version");
const projectGitEl = document.getElementById("project-git");
const projectDescriptionEl = document.getElementById("project-description");
const editProjectBtn = document.getElementById("edit-project-btn");

let currentProjectId = null;
let currentProject = null;

function createEditProjectDialog() {
    const dialog = document.createElement("dialog");
    dialog.className = "modal-dialog";
    dialog.id = "edit-project-dialog";
    dialog.innerHTML = `
        <div class="modal-header">
            <h3>Редактирование проекта</h3>
        </div>
        <form class="modal-form" id="edit-project-form">
            <label class="modal-field">
                Название проекта *
                <input class="field" name="name" type="text" required>
            </label>
            <label class="modal-field">
                Описание проекта
                <textarea class="field" name="description" placeholder="Краткое описание проекта"></textarea>
            </label>
            <div class="modal-row">
                <label class="modal-field">
                    Git Remote URL *
                    <input class="field" name="gitRemoteUrl" type="text" required>
                </label>
                <label class="modal-field">
                    Версия ПО *
                    <input class="field" name="softwareVersion" type="text" required>
                </label>
            </div>
            <p class="form-error" id="edit-project-error" hidden></p>
            <div class="modal-actions">
                <button class="button dark" id="cancel-edit-project" type="button">Отмена</button>
                <button class="button" type="submit">Сохранить</button>
            </div>
        </form>
    `;
    document.body.appendChild(dialog);
    return dialog;
}

const get = id => document.getElementById(id);
const editDialog = createEditProjectDialog();
const editForm = get("edit-project-form");
const membersTable = get("project-members");
const invitesTable = get("project-invites");
const inviteButton = get("invite-member-btn");

let currentUser;
let members = [];
let invitations = [];
let editVersion;
let transferVersion;
let deleteVersion;
let revokeId;

function projectRoute() {
    return "/projects/" + encodeURIComponent(currentProjectId);
}

function showStatus(message) {
    const status = get("project-admin-status");
    status.textContent = message;
    status.hidden = !message;
}

function rolesText(roles) {
    return roles.map(role => ROLE_LABELS[role] || role).join(", ");
}

function memberLabel(member) {
    return "@" + member.username + " (" + member.fullName + ")";
}

function tableButton(label, action, className = "dark") {
    return '<button class="button ' + className + '" type="button" data-action="' + action + '">' + label + '</button>';
}

function renderMembers(isLeader) {
    membersTable.innerHTML = members.map((member, index) => {
        const self = member.userId === currentUser.id;
        let actions = "";
        if (isLeader) {
            actions = self
                ? tableButton("Передать руководство", "transfer", "") + tableButton("Изменить свои роли", "own-roles")
                : tableButton("Изменить роли", "roles") + tableButton("Исключить", "exclude");
        }
        return '<tr data-user="' + escapeHtml(member.userId) + '">' +
            '<td>' + String(index + 1).padStart(2, "0") + '</td>' +
            '<td><strong>' + escapeHtml(memberLabel(member)) + (self ? ' — вы' : '') + '</strong>' +
            '<small>' + escapeHtml(rolesText(member.roles)) + '</small></td>' +
            '<td><span class="member-status">Активен</span></td>' +
            '<td>' + (member.activeTicketsInWorkCount ? member.activeTicketsInWorkCount + ' в работе' : '—') + '</td>' +
            '<td>' + escapeHtml(formatDate(member.joinedAt)) + '</td>' +
            '<td><div class="actions">' + (actions || '—') + '</div></td></tr>';
    }).join("") || '<tr><td colspan="6" class="response-status">Участников нет.</td></tr>';
    get("members-count").textContent = "Участников: " + members.length;
}

function renderInvitations() {
    const pending = invitations.filter(invite => invite.status === "Pending");
    invitesTable.innerHTML = pending.map((invite, index) =>
        '<tr data-invite="' + escapeHtml(invite.id) + '">' +
        '<td>' + String(index + 1).padStart(2, "0") + '</td>' +
        '<td><strong>' + escapeHtml(invite.email) + '</strong><small>Пригласил ' +
        escapeHtml(invite.inviterName) + ' · ' + escapeHtml(formatDate(invite.sentAt)) + '</small></td>' +
        '<td><span class="member-status">Ожидает</span></td>' +
        '<td>' + escapeHtml(rolesText(invite.offeredRoles)) + '</td>' +
        '<td>до ' + escapeHtml(formatDate(invite.expiresAt)) + '</td>' +
        '<td>' + tableButton("Отозвать", "revoke") + '</td></tr>'
    ).join("") || '<tr><td colspan="6" class="response-status">Активных приглашений нет.</td></tr>';
    get("invites-count").textContent = "Активных приглашений: " + pending.length;
}

function renderProject(project) {
    currentProject = project;
    windowTitleEl.textContent = "Настройки проекта — " + project.name;
    settingsTitleEl.textContent = "Настройки проекта: " + project.name;
    projectNameEl.textContent = project.name;
    projectVersionEl.textContent = "Версия ПО: " + project.softwareVersion;
    projectGitEl.textContent = "Git: " + project.gitRemoteUrl;
    projectDescriptionEl.textContent = "Описание: " + (project.description || "Без описания");

    const isLeader = project.leaderId === currentUser.id;
    editProjectBtn.hidden = !isLeader;
    inviteButton.hidden = !isLeader;
    get("project-danger").hidden = !isLeader;
    get("invite-settings").hidden = !isLeader;
    renderMembers(isLeader);
    renderInvitations();
}

async function loadProject() {
    const [project, roster] = await Promise.all([
        apiRequest(projectRoute()),
        apiRequest(projectRoute() + "/members")
    ]);
    members = roster;
    invitations = project.leaderId === currentUser.id ? await apiRequest(projectRoute() + "/invites") : [];
    renderProject(project);
}

function openForm(dialog) {
    const form = dialog.querySelector("form");
    form.reset();
    showFormError(form);
    dialog.showModal();
    return form;
}

async function save(dialog, send, path, method, data, message, suffix = "") {
    const result = await send(path, method, data);
    dialog.close();
    showStatus((result?.message || message || "") + suffix);
    try {
        await loadProject();
    } catch (error) {
        showStatus(error.message);
    }
}

bindDialog(editDialog, null, [get("cancel-edit-project")]);
editProjectBtn.addEventListener("click", () => {
    const form = openForm(editDialog);
    editVersion = currentProject.version;
    for (const field of ["name", "description", "softwareVersion", "gitRemoteUrl"]) {
        form.elements.namedItem(field).value = currentProject[field] || "";
    }
});
bindCommandForm(editForm, (data, send) => save(editDialog, send, projectRoute(), "PUT", {
    name: data.get("name").trim(),
    description: data.get("description").trim() || null,
    softwareVersion: data.get("softwareVersion").trim(),
    gitRemoteUrl: data.get("gitRemoteUrl").trim(),
    version: editVersion
}, "Настройки сохранены."), async () => {
    await loadProject();
    editVersion = currentProject.version;
});

const inviteDialog = get("invite-member-dialog");
inviteButton.addEventListener("click", () => openForm(inviteDialog));
bindCommandForm(inviteDialog.querySelector("form"), (data, send) => {
    const roles = data.getAll("roles");
    if (!roles.length) throw new Error("Выберите минимум одну функциональную роль.");
    return save(inviteDialog, send, projectRoute() + "/invites", "POST", {
        recipient: data.get("recipient").trim(),
        roles
    }, "Приглашение отправлено.");
}, loadProject);

const revokeDialog = get("revoke-invite-dialog");
invitesTable.addEventListener("click", event => {
    const button = event.target.closest('button[data-action="revoke"]');
    if (!button) return;
    const invite = invitations.find(item => item.id === button.closest("tr").dataset.invite);
    if (!invite) return;
    revokeId = invite.id;
    get("revoke-invite-details").textContent = invite.email + " — " + rolesText(invite.offeredRoles) +
        ", действует до " + formatDate(invite.expiresAt);
    openForm(revokeDialog);
});
bindCommandForm(revokeDialog.querySelector("form"), (_data, send) =>
    save(revokeDialog, send, "/invites/" + encodeURIComponent(revokeId) + "/revoke", "POST"), loadProject);

function renderImpact(box, impact) {
    const groups = [
        ["Останутся без исполнителя", impact.releasedAssignments],
        ["Ожидающие отправки будут отменены", impact.cancelledSubmissions],
        ["На ревью не останется тестировщика", impact.reviewsWithoutTester]
    ];
    const list = document.createElement("ul");
    for (const [label, tickets] of groups) {
        if (!tickets.length) continue;
        const item = document.createElement("li");
        item.textContent = label + ": " + tickets.map(ticket => "#BUG-" + ticket.number + " " + ticket.title).join(", ");
        list.append(item);
    }
    if (list.childElementCount) {
        box.replaceChildren(list);
    } else {
        box.textContent = "Изменение не затронет назначения и ревью.";
    }
    box.hidden = false;
}

function bindComposition(id, exclude) {
    const dialog = get(id);
    const form = dialog.querySelector("form");
    const box = dialog.querySelector("[data-composition-preview]");
    const submit = form.querySelector('button[type="submit"]:not([value="cancel"])');
    let member;
    let impact;

    function resetImpact() {
        impact = null;
        box.hidden = true;
        submit.textContent = "Проверить последствия";
    }

    form.addEventListener("change", resetImpact);
    bindCommandForm(form, async (data, send) => {
        const roles = exclude ? [] : data.getAll("roles");
        if (!exclude && !roles.length) throw new Error("Выберите минимум одну функциональную роль.");
        const route = projectRoute() + "/members/" + encodeURIComponent(member.userId);
        if (!impact) {
            const analyzed = await apiRequest(route + "/impact", {
                method: "POST",
                body: JSON.stringify({ roles, exclude })
            });
            const currentRoles = new FormData(form).getAll("roles");
            if (JSON.stringify(roles) === JSON.stringify(currentRoles)) {
                impact = analyzed;
                renderImpact(box, impact);
                submit.textContent = exclude ? "Исключить" : "Подтвердить изменение";
            }
            return;
        }
        const payload = { roles, exclude, confirmation: impact.confirmation };
        const warning = impact.reviewsWithoutTester?.length
            ? " Предупреждение: на ревью не осталось тестировщика для " +
              impact.reviewsWithoutTester.map(ticket => "#BUG-" + ticket.number).join(", ") + "."
            : "";
        await save(dialog, send, exclude ? route : route + "/roles", exclude ? "DELETE" : "PUT", payload, "", warning);
    }, async () => {
        resetImpact();
        await loadProject();
    });

    return next => {
        member = next;
        openForm(dialog);
        resetImpact();
        if (exclude) {
            get("remove-member-question").textContent = "Исключить @" + member.username + " из проекта?";
            return;
        }
        form.elements.namedItem("memberDisplay").value = memberLabel(member);
        for (const input of form.querySelectorAll('input[name="roles"]')) {
            input.checked = member.roles.includes(input.value);
        }
    };
}

const composition = {
    roles: bindComposition("edit-member-roles-dialog", false),
    "own-roles": bindComposition("edit-own-roles-dialog", false),
    exclude: bindComposition("remove-member-dialog", true)
};

const transferDialog = get("transfer-ownership-dialog");
function openTransfer() {
    const form = openForm(transferDialog);
    transferVersion = currentProject.version;
    const options = members.filter(member => member.userId !== currentUser.id)
        .map(member => new Option(memberLabel(member), member.userId));
    form.elements.namedItem("newLeader").replaceChildren(new Option("Выберите участника", ""), ...options);
}
bindCommandForm(transferDialog.querySelector("form"), (data, send) =>
    save(transferDialog, send, projectRoute() + "/leadership", "POST", {
        userId: data.get("newLeader"),
        password: data.get("currentPassword"),
        version: transferVersion
    }), async () => {
    await loadProject();
    transferVersion = currentProject.version;
});

membersTable.addEventListener("click", event => {
    const button = event.target.closest("button[data-action]");
    if (!button) return;
    const member = members.find(item => item.userId === button.closest("tr").dataset.user);
    if (!member) return;
    if (button.dataset.action === "transfer") {
        openTransfer();
    } else {
        composition[button.dataset.action]?.(member);
    }
});

const deleteDialog = get("delete-project-dialog");
function showDeleteLabel() {
    get("delete-confirm-label").textContent = "Введите «" + currentProject.name + "» для подтверждения *";
}
get("delete-project-btn").addEventListener("click", () => {
    deleteVersion = currentProject.version;
    showDeleteLabel();
    openForm(deleteDialog);
});
bindCommandForm(deleteDialog.querySelector("form"), async (data, send) => {
    const exactName = data.get("projectNameConfirmation");
    if (exactName !== currentProject.name) throw new Error("Введите точное название проекта.");
    await send(projectRoute(), "DELETE", { exactName, version: deleteVersion });
    window.location.assign("SCREEN_PROJECTS_AND_INVITES.html");
}, async () => {
    await loadProject();
    deleteVersion = currentProject.version;
    showDeleteLabel();
});

async function init() {
    try {
        currentUser = await loadCurrentUser();
        currentProjectId = getQueryParam("projectId") || (await apiRequest("/projects"))[0]?.id;
        if (!currentProjectId) {
            showStatus("Проект не найден. Создайте проект на главном экране.");
            return;
        }
        const query = "?projectId=" + encodeURIComponent(currentProjectId);
        navSettingsEl.href = "SCREEN_PROJECT_SETTINGS.html" + query;
        navRegistryEl.href = "SCREEN_TICKET_REGISTRY.html" + query;
        await loadProject();
    } catch (error) {
        showStatus("Ошибка загрузки: " + error.message);
    }
}

init();
