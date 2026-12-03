const windowTitleEl = document.getElementById("window-title");
const settingsTitleEl = document.getElementById("settings-title");
const navSettingsEl = document.getElementById("nav-settings");
const navRegistryEl = document.getElementById("nav-registry");

const projectParamsEl = document.getElementById("project-params");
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
            <h3>Редактировать проект</h3>
            <button class="button dark" id="close-edit-project" type="button">✕</button>
        </div>
        <form class="modal-form" id="edit-project-form">
            <label class="modal-field">
                Название проекта *
                <input class="field" name="name" type="text" required>
            </label>
            <label class="modal-field">
                Описание
                <textarea class="field" name="description" placeholder="Краткое описание проекта"></textarea>
            </label>
            <label class="modal-field">
                Версия ПО *
                <input class="field" name="softwareVersion" type="text" required>
            </label>
            <label class="modal-field">
                Git Remote URL *
                <input class="field" name="gitRemoteUrl" type="text" required>
            </label>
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

const editDialog = createEditProjectDialog();
const editForm = document.getElementById("edit-project-form");
const editError = document.getElementById("edit-project-error");

bindDialog(
    editDialog,
    null,
    [
        document.getElementById("close-edit-project"),
        document.getElementById("cancel-edit-project")
    ]
);

editProjectBtn.addEventListener("click", () => {
    if (!currentProject) {
        return;
    }

    editError.hidden = true;
    editForm.elements.name.value = currentProject.name || "";
    editForm.elements.description.value = currentProject.description || "";
    editForm.elements.softwareVersion.value = currentProject.softwareVersion || "";
    editForm.elements.gitRemoteUrl.value = currentProject.gitRemoteUrl || "";
    editDialog.showModal();
});

editForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    editError.hidden = true;

    const formData = new FormData(editForm);
    const payload = {
        name: formData.get("name")?.toString().trim(),
        description: formData.get("description")?.toString().trim() || null,
        softwareVersion: formData.get("softwareVersion")?.toString().trim(),
        gitRemoteUrl: formData.get("gitRemoteUrl")?.toString().trim()
    };

    try {
        const updated = await apiRequest(`/projects/${encodeURIComponent(currentProjectId)}`, {
            method: "PUT",
            body: JSON.stringify(payload)
        });
        renderProject(updated);
        editDialog.close();
    } catch (error) {
        editError.textContent = error.message;
        editError.hidden = false;
    }
});

function renderProject(project) {
    currentProject = project;
    windowTitleEl.textContent = `Настройки проекта — ${project.name}`;
    settingsTitleEl.textContent = `Настройки проекта: ${project.name}`;

    projectNameEl.textContent = project.name;
    projectVersionEl.textContent = `Версия ПО: ${project.softwareVersion}`;
    projectGitEl.textContent = `Git: ${project.gitRemoteUrl}`;
    projectDescriptionEl.textContent = `Описание: ${project.description || "Без описания"}`;
    editProjectBtn.hidden = false;
}

async function resolveProjectId() {
    const fromUrl = getQueryParam("projectId");
    if (fromUrl) {
        return fromUrl;
    }
    const projects = await apiRequest("/projects");
    return projects?.[0]?.id || null;
}

async function loadProject() {
    const project = await apiRequest(`/projects/${encodeURIComponent(currentProjectId)}`);
    renderProject(project);
}

async function init() {
    try {
        await loadCurrentUser();
        currentProjectId = await resolveProjectId();

        if (!currentProjectId) {
            projectParamsEl.innerHTML = '<span class="params-value">Проект не найден. Создайте проект на главном экране.</span>';
            return;
        }

        const query = `?projectId=${encodeURIComponent(currentProjectId)}`;
        navSettingsEl.href = `SCREEN_PROJECT_SETTINGS.html${query}`;
        navRegistryEl.href = `SCREEN_TICKET_REGISTRY.html${query}`;

        await loadProject();
    } catch (error) {
        projectParamsEl.innerHTML = `<span class="params-value">Ошибка загрузки: ${escapeHtml(error.message)}</span>`;
    }
}

init();
