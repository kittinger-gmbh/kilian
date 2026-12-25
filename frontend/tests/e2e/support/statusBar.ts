import { expect, type Page } from "@playwright/test";

// A sale's text in the status bar ("Verkauf … abgeschlossen. Beleg wird gedruckt …") is replaced by the outcome of its
// receipt print, which the browser asks for at once and then every 500 ms: it is on screen for half a second at most, and
// not at all for a moment a test can count on when the print is done at the first question (a card sale). `toBeVisible`
// looks now and then and can miss it. `watchStatusBar` records every message the bar shows instead: start it before the
// action that causes the message, then ask the record.

/** The messages the status bar of this page showed since the watch started. */
export interface StatusBarWatch {
  /** Waits for a message that matches and returns its text. */
  expectMessage(pattern: RegExp, options?: { timeout?: number }): Promise<string>;
}

type RecordingWindow = Window & {
  statusMessages?: string[];
  statusObserver?: MutationObserver;
};

/**
 * Starts recording the status bar of the current document (a reload or `goto` ends the record). Messages already on screen
 * are not part of it, so an earlier sale of the same amount cannot satisfy a later expectation.
 */
export async function watchStatusBar(page: Page): Promise<StatusBarWatch> {
  await page.evaluate(() => {
    const recording = window as RecordingWindow;
    const messages: string[] = [];
    const shown = () =>
      Array.from(
        document.querySelectorAll('[role="status"] > [data-tone], [role="alert"] > [data-tone]'),
      )
        .filter((message) => message.checkVisibility())
        .map((message) => message.textContent ?? "");
    let last = shown();
    recording.statusObserver?.disconnect();
    recording.statusMessages = messages;
    recording.statusObserver = new MutationObserver(() => {
      const now = shown();
      messages.push(...now.filter((text) => !last.includes(text)));
      last = now;
    });
    recording.statusObserver.observe(document.body, {
      subtree: true,
      childList: true,
      characterData: true,
    });
  });

  return {
    async expectMessage(pattern, options) {
      let found: string | undefined;
      let seen: string[] = [];
      await expect
        .poll(
          async () => {
            seen = await page.evaluate(() => (window as RecordingWindow).statusMessages ?? []);
            found = seen.find((text) => pattern.test(text));
            return found === undefined ? seen : true;
          },
          { message: `a status bar message matching ${pattern}`, ...options },
        )
        .toBe(true);
      return found!;
    },
  };
}
