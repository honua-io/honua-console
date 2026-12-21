document.addEventListener('click', async event => {
    if (!event.target.closest?.('[data-agent-handoff]')) return;
    const text = document.querySelector('[data-local-agent-prompt]')?.textContent?.trim();
    const status = document.querySelector('[data-agent-handoff-status]');
    try {
        await navigator.clipboard.writeText(text || '');
        if (status) status.textContent = 'Copied. Paste this into your local agent.';
    } catch {
        if (status) status.textContent = 'Select and copy the request above, then paste it into your local agent.';
    }
});
