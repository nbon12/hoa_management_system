/**
 * Opens a signed link in a new tab. The tab opens at once, while the click still counts as the person's own, so
 * pop-up blockers allow it; the address follows when the server answers. Rejects, and closes the tab, if it doesn't.
 */
export async function openInTab(getUrl: () => Promise<string>): Promise<void> {
  const tab = window.open('about:blank', '_blank');
  try {
    const url = await getUrl();
    if (tab) {
      // 020-D FR-D6: sever the opener BEFORE navigating — after is a reverse-tabnabbing window.
      tab.opener = null;
      tab.location.href = url;
    } else {
      window.open(url, '_blank', 'noopener,noreferrer');
    }
  } catch (e) {
    tab?.close();
    throw e;
  }
}
