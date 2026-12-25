const get = id => document.getElementById(id);
const ticketId = getQueryParam("ticketId") || getQueryParam("ticket");
const statusBanner = get("card-status-banner");
const actionsBox = get("status-actions-box");
const assignForm = get("assign-form");
const priorityForm = get("priority-form");
const deadlineForm = get("deadline-form");
const reviewForm = get("review-form");
const rejectForm = get("reject-review-dialog").querySelector("form");
const commentForm = get("comment-form");
const commentFiles = get("comment-files");
const sendAction = createCommandSender();

const RESOLUTION_LABELS = {
    Fixed: "Исправлен",
    NotABug: "Не баг",
    Duplicate: "Дубликат",
    CannotReproduce: "Не воспроизводится"
};

const SUBMISSION_STATE_LABELS = {
    Pending: "Ожидает ревью",
    Accepted: "Принята",
    Returned: "Возвращена на доработку",
    Cancelled: "Отменена"
};

let actor;
let ticket;
let members = [];
let actionPending = false;

function ticketRoute() {
    return "/tickets/" + encodeURIComponent(ticketId);
}

function showBanner(message) {
    statusBanner.textContent = message;
    statusBanner.hidden = !message;
}

function paragraphs(values) {
    return values.map(value => '<p class="detail-line">' + escapeHtml(value) + '</p>').join("");
}

function attachmentLinks(files) {
    return files.map(file =>
        '<p class="detail-line">📎 <a href="/api/attachments/' + encodeURIComponent(file.id) +
        '" data-attachment="' + escapeHtml(file.id) + '" data-filename="' + escapeHtml(file.fileName) + '">' +
        escapeHtml(file.fileName) + '</a></p>'
    ).join("");
}

function cardLink(id, label) {
    return '<p class="detail-line"><a href="SCREEN_TICKET_CARD.html?ticketId=' + encodeURIComponent(id) +
        '&amp;projectId=' + encodeURIComponent(ticket.projectId) + '">' + escapeHtml(label) + '</a></p>';
}

function memberName(userId) {
    if (!userId) return "Участник";
    const found = members.find(member => member.userId === userId);
    return found ? `${found.fullName} (@${found.username})` : "Участник";
}

function attemptDescription(attempt) {
    return "Попытка " + attempt.attemptNo + " · " + (RESOLUTION_LABELS[attempt.kind] || attempt.kind) +
        (attempt.release ? " · релиз " + attempt.release : "");
}

function renderSubmissions() {
    const submissions = [...(ticket.submissions || [])].sort((a, b) => a.attemptNo - b.attemptNo);
    get("submissions-title").textContent = `ПОПЫТКИ И РЕШЕНИЯ (${submissions.length}):`;
    if (!submissions.length) {
        get("ticket-submissions").innerHTML = paragraphs(["Отправок на ревью пока нет."]);
        return;
    }

    get("ticket-submissions").innerHTML = submissions.map(attempt => {
        const stateLabel = SUBMISSION_STATE_LABELS[attempt.state] || attempt.state;
        const header = `<div class="submission-header">
            <strong>${escapeHtml(attemptDescription(attempt))}</strong>
            <span class="badge">${escapeHtml(stateLabel)}</span>
        </div>`;
        const meta = `<p class="detail-line"><small>${escapeHtml(memberName(attempt.authorId))} · ${escapeHtml(formatDateTime(attempt.submittedAt))}</small></p>`;
        const reason = attempt.reason ? paragraphs([attempt.reason]) : "";
        const mr = attempt.changeUrl
            ? `<p class="detail-line"><a href="${escapeHtml(attempt.changeUrl)}" target="_blank" rel="noopener noreferrer">MR / коммит</a></p>`
            : "";
        const dup = attempt.selectedDuplicateId ? cardLink(attempt.selectedDuplicateId, "Выбранный исходный тикет") : "";
        const cancel = attempt.cancelReason ? paragraphs([`Отменена: ${attempt.cancelReason}`]) : "";
        const files = attachmentLinks(attempt.files || []);
        let decisionHtml = "";
        if (attempt.decision) {
            const verdict = attempt.decision.accepted ? "Принято" : "Возвращено на доработку";
            decisionHtml = `<div class="submission-decision">
                <p class="detail-line"><strong>${escapeHtml(verdict)}</strong> · ${escapeHtml(memberName(attempt.decision.reviewerId))} · ${escapeHtml(formatDateTime(attempt.decision.decidedAt))}</p>
                ${attempt.decision.remark ? paragraphs([attempt.decision.remark]) : ""}
                ${attachmentLinks(attempt.decision.files || [])}
            </div>`;
        }
        return `<article class="submission-item">${header}${meta}${reason}${mr}${dup}${cancel}${files}${decisionHtml}</article>`;
    }).join("");
}

function renderLinks() {
    const links = (ticket.submissions || []).map(attempt => {
        let details = "";
        if (attempt.changeUrl) {
            details += `<p class="detail-line">Попытка ${escapeHtml(attempt.attemptNo)}: <a href="${escapeHtml(attempt.changeUrl)}" target="_blank" rel="noopener noreferrer">${escapeHtml(attempt.changeUrl)}</a></p>`;
        }
        if (attempt.selectedDuplicateId) {
            details += cardLink(attempt.selectedDuplicateId, `Попытка ${attempt.attemptNo}: выбранный исходный тикет`);
        }
        return details;
    }).join("");
    get("ticket-links").innerHTML =
        (ticket.canonicalOriginalId ? cardLink(ticket.canonicalOriginalId, "Канонический оригинал") : "") +
        (links || paragraphs(["Ссылок пока нет."]));
}

function renderTicket() {
    get("ticket-number").textContent = "#BUG-" + ticket.ticketNumber;
    get("ticket-status").textContent = STATUS_LABELS[ticket.status] || ticket.status;
    get("ticket-meta").textContent = "Автор: " + ticket.authorName + " · " + ticket.discoveryVersion;
    get("ticket-title").textContent = ticket.title;
    get("window-title").textContent = "#BUG-" + ticket.ticketNumber + " — " + ticket.title;

    const projectQuery = "?projectId=" + encodeURIComponent(ticket.projectId);
    get("back-to-registry").href = "SCREEN_TICKET_REGISTRY.html" + projectQuery;
    get("nav-current-card").href = "SCREEN_TICKET_CARD.html" + projectQuery + "&ticketId=" + encodeURIComponent(ticket.id);

    get("ticket-steps").innerHTML = paragraphs([
        ...ticket.reproductionSteps.split(/\r?\n/).filter(Boolean),
        "Фактический результат: " + ticket.actual,
        "Ожидаемый результат: " + ticket.expected
    ]);
    get("ticket-attachments").innerHTML = attachmentLinks(ticket.files) || paragraphs(["Вложений нет."]);
    get("ticket-history").innerHTML = paragraphs(ticket.history.map(entry =>
        formatDateTime(entry.timestamp) + " · " + entry.performedByName + ": " + entry.eventDescription +
        (entry.reason ? " · " + entry.reason : "")
    )) || paragraphs(["История пока пуста."]);
    renderSubmissions();
    renderLinks();

    get("comments-title").textContent = "ОБСУЖДЕНИЕ (" + ticket.comments.length + "):";
    get("ticket-comments").innerHTML = ticket.comments.map(comment =>
        '<p class="detail-line"><strong>' + escapeHtml(comment.authorName) + '</strong> · ' +
        escapeHtml(formatDateTime(comment.createdAt)) + '</p>' +
        paragraphs([comment.text]) + attachmentLinks(comment.files)
    ).join("") || paragraphs(["Комментариев пока нет."]);

    get("ticket-assignee-box").innerHTML = paragraphs([ticket.assigneeName || "Не назначен"]);
    get("ticket-priority-box").innerHTML = paragraphs([ticket.priority]);
    get("ticket-deadline-box").innerHTML = paragraphs([formatDate(ticket.deadline)]);
    renderActions();
}

async function loadTicket() {
    const details = await apiRequest(ticketRoute());
    members = await apiRequest("/projects/" + encodeURIComponent(details.projectId) + "/members");
    ticket = details;
    renderTicket();
}

async function refreshAfterChange(result, fallback) {
    showBanner(result?.message || fallback);
    try {
        await loadTicket();
    } catch (error) {
        showBanner(error.message);
    }
}

async function changeStatus(path, body, fallback) {
    const result = await sendAction(ticketRoute() + path, "POST", { ...body, version: ticket.version });
    await refreshAfterChange(result, fallback);
}

function addAction(id, label, action, secondary = false) {
    const button = document.createElement("button");
    button.id = id;
    button.className = secondary ? "button dark" : "button";
    button.type = "button";
    button.textContent = label;
    button.addEventListener("click", async () => {
        if (actionPending) return;
        actionPending = true;
        button.disabled = true;
        try {
            await action();
        } catch (error) {
            showBanner(error.message);
            if (error.status === 409) {
                try {
                    await loadTicket();
                } catch (reloadError) {
                    showBanner(error.message + " " + reloadError.message);
                }
            }
        } finally {
            button.disabled = false;
            actionPending = false;
        }
    });
    actionsBox.append(button);
}

function renderActions() {
    const roles = members.find(member => member.userId === actor.id)?.roles || [];
    const leader = roles.includes("Leader");
    const tester = roles.includes("Tester");
    const developer = roles.includes("Developer");
    const assignee = developer && ticket.assigneeId === actor.id;
    const open = ticket.status !== "Closed";
    get("open-assign-dialog").hidden = !(tester || leader) || !["New", "InProgress"].includes(ticket.status);
    get("open-priority-dialog").hidden = !open || !(tester || leader);
    get("open-deadline-dialog").hidden = !open ||
        !(leader || assignee && (!ticket.deadlineSetById || ticket.deadlineSetById === actor.id));

    const noticeBox = get("ticket-state-notice");
    const notices = [];
    let isWarningNotice = false;

    const attempt = ticket.submissions.find(item => item.id === ticket.pendingSubmissionId);
    if (ticket.status === "OnReview" && attempt) {
        if (attempt.authorId === actor.id) {
            notices.push(paragraphs(["Это ваша отправка — ожидает проверки другим тестировщиком."]));
        }
        const otherTesters = members.filter(m => m.roles.includes("Tester") && m.userId !== attempt.authorId);
        if (otherTesters.length === 0) {
            isWarningNotice = true;
            notices.push(paragraphs(["На ревью не осталось тестировщика: назначьте роль «Тестировщик» другому участнику."]));
        }
    }

    if (ticket.status === "InProgress") {
        const returned = [...ticket.submissions].reverse().find(s => s.state === "Returned");
        if (returned) {
            isWarningNotice = true;
            notices.push(paragraphs([
                "Возвращён на доработку" + (returned.decision?.remark ? ": " + returned.decision.remark : ".")
            ]));
        }
    }

    if (ticket.status === "New" && !ticket.assigneeId) {
        const lastAssignEvent = [...ticket.history].reverse().find(h =>
            h.action === "Назначен исполнитель" || h.action === "Снято назначение после изменения состава");
        if (lastAssignEvent?.action === "Снято назначение после изменения состава") {
            isWarningNotice = true;
            notices.push(paragraphs(["Назначение снято после изменения состава команды."]));
        }
    }

    if (ticket.status === "Closed") {
        const accepted = ticket.submissions.find(s => s.id === ticket.acceptedSubmissionId || s.state === "Accepted");
        if (accepted) {
            if (accepted.kind === "Fixed") {
                notices.push(paragraphs(["Причина закрытия: Исправлен" + (accepted.release ? " · релиз " + accepted.release : "")]));
            } else if (accepted.kind === "NotABug") {
                notices.push(paragraphs(["Причина закрытия: Не баг" + (accepted.reason ? " · " + accepted.reason : "")]));
            } else if (accepted.kind === "Duplicate") {
                const origId = ticket.canonicalOriginalId || accepted.selectedDuplicateId;
                notices.push(paragraphs(["Причина закрытия: Дубликат"]) + (origId ? cardLink(origId, "Открыть исходный тикет") : ""));
            } else if (accepted.kind === "CannotReproduce") {
                notices.push(paragraphs(["Причина закрытия: Не воспроизводится" + (accepted.reason ? " · " + accepted.reason : "")]));
            }
        }
    }

    noticeBox.innerHTML = notices.join("");
    noticeBox.hidden = notices.length === 0;
    noticeBox.classList.toggle("state-notice-warn", isWarningNotice);

    actionsBox.replaceChildren();
    get("status-actions-title").textContent = "ДЕЙСТВИЯ ПО СТАТУСУ «" +
        (STATUS_LABELS[ticket.status] || ticket.status).toUpperCase() + "»:";
    if (ticket.status === "New" && !ticket.assigneeId && developer) {
        addAction("btn-take-ticket", "Взять в работу", () => changeStatus("/take", {}, "Тикет в работе."));
    }
    if (ticket.status === "New" && assignee) {
        addAction("btn-start-ticket", "Начать работу", () => changeStatus("/start", {}, "Тикет в работе."));
    }
    if (ticket.status === "InProgress" && assignee) {
        addAction("btn-open-review", "Отправить на ревью", () => {
            openTicketForm(reviewForm);
            updateReviewFields();
        });
    }

    if (ticket.status === "OnReview" && attempt) {
        actionsBox.innerHTML = paragraphs([attemptDescription(attempt)]);
        if (tester && attempt.authorId !== actor.id) {
            const decision = "/submissions/" + encodeURIComponent(attempt.id) + "/decision";
            addAction("btn-verify-approve", "Подтвердить", () =>
                changeStatus(decision, { approved: true }, "Результат принят."));
            addAction("btn-verify-reject", "На доработку", () => {
                rejectForm.dataset.attempt = attempt.id;
                openTicketForm(rejectForm);
            }, true);
        }
    }

    if (!actionsBox.childElementCount) {
        const fallback = !open ? "Тикет закрыт." : (attempt?.authorId === actor.id ? "Это ваша отправка." : "Нет доступных действий.");
        actionsBox.innerHTML = paragraphs([fallback]);
    }
}

function openTicketForm(form) {
    form.reset();
    showFormError(form);
    form.dataset.version = ticket.version;
    form.closest("dialog").showModal();
}

function bindTicketForm(form, path, method, buildPayload, message) {
    bindCommandForm(form, async (data, send) => {
        const payload = await buildPayload(data);
        payload.version = Number(form.dataset.version);
        const route = typeof path === "function" ? path() : path;
        const result = await send(ticketRoute() + route, method, payload);
        await refreshAfterChange(result, message);
        form.closest("dialog").close();
    }, async () => {
        await loadTicket();
        form.dataset.version = ticket.version;
        if (form === deadlineForm) get("current-deadline").value = formatDate(ticket.deadline);
    });
}

const assignDialog = get("assign-dialog");
bindDialog(assignDialog, null, [get("close-assign-dialog"), get("cancel-assign-dialog")]);
get("open-assign-dialog").addEventListener("click", () => {
    const select = get("assign-member-select");
    const available = members.filter(member => member.roles.includes("Developer") && member.userId !== ticket.assigneeId);
    openTicketForm(assignForm);
    select.replaceChildren(new Option("Выберите разработчика", ""), ...available.map(member =>
        new Option(member.fullName + " (@" + member.username + ")", member.userId)));
});
bindTicketForm(assignForm, "/assign", "PATCH", data => ({
    assigneeId: data.get("assigneeId"),
    reason: data.get("reason").trim()
}));

bindDialog(get("priority-dialog"), null, [get("cancel-priority-dialog")]);
get("open-priority-dialog").addEventListener("click", () => {
    openTicketForm(priorityForm);
    get("current-priority").value = ticket.priority;
    priorityForm.elements.namedItem("priority").value = ticket.priority;
});
bindTicketForm(priorityForm, "/priority", "PATCH", data => ({
    priority: data.get("priority"),
    reason: data.get("reason").trim()
}));

bindDialog(get("deadline-dialog"), null, [get("cancel-deadline-dialog")]);
get("open-deadline-dialog").addEventListener("click", () => {
    openTicketForm(deadlineForm);
    get("current-deadline").value = formatDate(ticket.deadline);
    deadlineForm.elements.namedItem("deadline").value = ticket.deadline || "";
});
bindTicketForm(deadlineForm, "/deadline", "PATCH", data => ({
    deadline: data.get("deadline"),
    reason: data.get("reason").trim() || null
}));

function updateReviewFields() {
    const resolution = reviewForm.elements.namedItem("resolution").value;
    const fixed = resolution === "Fixed";
    const requirements = {
        mergeRequestUrl: fixed,
        releaseVersion: fixed,
        originalTicketNumber: resolution === "Duplicate",
        justification: !fixed
    };
    for (const [name, required] of Object.entries(requirements)) {
        const input = reviewForm.elements.namedItem(name);
        input.disabled = !required;
        input.required = required;
    }
}

async function resolveDuplicate(number) {
    const match = /^#?(?:BUG-)?([1-9]\d*)$/i.exec(number.trim());
    if (!match) throw new Error("Укажите номер исходного тикета, например #BUG-101.");
    const results = await apiRequest("/projects/" + encodeURIComponent(ticket.projectId) +
        "/tickets?q=" + encodeURIComponent(match[1]));
    const original = results.find(item => String(item.ticketNumber) === match[1] && item.id !== ticket.id);
    if (!original) throw new Error("В этом проекте подходящий исходный тикет не найден.");
    return original.id;
}

bindDialog(get("review-dialog"), null, [get("close-review-dialog"), get("cancel-review-dialog")]);
reviewForm.elements.namedItem("attachments").accept = ATTACHMENT_ACCEPT;
reviewForm.elements.namedItem("resolution").addEventListener("change", updateReviewFields);
bindTicketForm(reviewForm, "/submissions", "POST", async data => {
    const resolution = data.get("resolution");
    const files = await encodeFiles(data.getAll("attachments"));
    if (resolution === "Fixed") {
        return { resolution, releaseVersion: data.get("releaseVersion").trim(), mergeRequestUrl: data.get("mergeRequestUrl").trim(), files };
    }
    const originalTicketId = resolution === "Duplicate" ? await resolveDuplicate(data.get("originalTicketNumber")) : null;
    return { resolution, originalTicketId, justification: data.get("justification").trim(), files };
}, "Результат отправлен на ревью.");

rejectForm.elements.namedItem("attachments").accept = ATTACHMENT_ACCEPT;
bindTicketForm(rejectForm, () => "/submissions/" + encodeURIComponent(rejectForm.dataset.attempt) + "/decision", "POST", async data => ({
    approved: false,
    comment: data.get("comment").trim(),
    files: await encodeFiles(data.getAll("attachments"))
}), "Результат возвращён на доработку.");

commentFiles.accept = ATTACHMENT_ACCEPT;
const fileNote = get("selected-files-note");
const emptyFileNote = fileNote.textContent;
commentFiles.addEventListener("change", () => {
    const names = Array.from(commentFiles.files, file => file.name);
    fileNote.textContent = names.length ? "Выбраны файлы: " + names.join(", ") : emptyFileNote;
});
bindCommandForm(commentForm, async (data, send) => {
    await send(ticketRoute() + "/comments", "POST", {
        text: data.get("text").trim(),
        files: await encodeFiles(data.getAll("attachments"))
    });
    commentForm.reset();
    fileNote.textContent = emptyFileNote;
    await refreshAfterChange(null, "Комментарий добавлен.");
});

document.querySelector(".details-panel").addEventListener("click", async event => {
    const link = event.target.closest("a[data-attachment]");
    if (!link) return;
    event.preventDefault();
    try {
        await downloadAttachment(link.dataset.attachment, link.dataset.filename);
    } catch (error) {
        showBanner(error.message);
    }
});

async function init() {
    try {
        actor = await loadCurrentUser();
        if (!ticketId) {
            showBanner("Выберите тикет в реестре.");
            return;
        }
        await loadTicket();
    } catch (error) {
        showBanner("Не удалось загрузить тикет: " + error.message);
    }
}

init();
