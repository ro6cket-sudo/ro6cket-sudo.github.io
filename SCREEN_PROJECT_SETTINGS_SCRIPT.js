const windowTitleEl = document.getElementById("window-title");
const settingsTitleEl = document.getElementById("settings-title");
const navSettingsEl = document.getElementById("nav-settings");
const navRegistryEl = document.getElementById("nav-registry");

const projectParamsEl = document.getElementById("project-params");
const projectNameEl = document.getElementById("project-name");
const projectVersionEl = document.getElementById("project-version");
const projectGitEl = document.getElementById("project-git");
const projectDescriptionEl = document.getElementById("project-description");

let currentProjectId = null;
let currentProject = null;

function renderProject(project) {
    currentProject = project;
    windowTitleEl.textContent = `Настройки проекта — ${project.name}`;
    settingsTitleEl.textContent = `Настройки проекта: ${project.name}`;

    projectNameEl.textContent = project.name;
    projectVersionEl.textContent = `Версия ПО: ${project.softwareVersion}`;
    projectGitEl.textContent = `Git: ${project.gitRemoteUrl}`;
    projectDescriptionEl.textContent = `Описание: ${project.description || "Без описания"}`;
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
