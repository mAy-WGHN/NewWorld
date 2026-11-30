import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { todayIso } from '../../core/dates';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { FaqEditor } from '../faq/faq-editor';
import { FaqDoc, docHasContent, emptyDoc } from '../faq/faq-models';
import { NewsApi, NewsDraft, NewsPost, NewsScope, SCOPES, formatDay, periodLabel, scopeLabel } from './news.api';

const blank = (): NewsDraft => ({ id: null, title: '', content: emptyDoc(), scope: 'day', date: todayIso(), important: false });

/**
 * "Kurier schreiben": the posts of the person (all of them with the right to manage), the editor, and "An alle freigeben" with the question before. A post
 * starts as a draft; releasing needs one confirmation, no second person. A released post can be corrected (it is changed for everybody at once), pulled back
 * into a draft or deleted. The service decides who may do what.
 */
@Component({
  selector: 'app-news-write',
  imports: [...PAGE_UI, FaqEditor],
  templateUrl: './news-write.page.html',
})
export class NewsWritePage {
  private readonly api = inject(NewsApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly scopes = SCOPES;
  protected readonly canManage = computed(() => this.auth.privileges().has('news:manage'));

  protected readonly posts = signal<NewsPost[] | null>(null);
  protected readonly draft = signal<NewsDraft | null>(null);
  /** The post whose release is being asked about (with "Mitarbeitende benachrichtigen"), or the one that is about to be deleted. */
  protected readonly releasing = signal<{ id: string; notify: boolean } | null>(null);
  protected readonly deleting = signal<string | null>(null);

  protected readonly scopeLabel = scopeLabel;
  protected readonly formatDay = formatDay;
  protected readonly periodOf = (p: NewsPost): string => periodLabel(p.scope, p.periodStart, p.periodEnd);
  protected readonly today = todayIso();

  constructor() {
    void this.reload();
  }

  private async reload(): Promise<void> {
    await this.action.run(async () => this.posts.set(await this.api.mine()));
  }

  protected newPost(): void {
    this.action.clear();
    this.releasing.set(null);
    this.draft.set(blank());
  }

  protected edit(post: NewsPost): void {
    this.action.clear();
    this.releasing.set(null);
    this.draft.set({ id: post.id, title: post.title, content: (post.content ?? emptyDoc()) as FaqDoc, scope: post.scope, date: post.periodStart, important: post.important });
  }

  protected set<K extends keyof NewsDraft>(field: K, value: NewsDraft[K]): void {
    this.draft.update((d) => (d ? { ...d, [field]: value } : d));
  }

  protected setText(field: 'title' | 'date', event: Event): void {
    this.set(field, (event.target as HTMLInputElement).value);
  }

  protected setScope(event: Event): void {
    this.set('scope', (event.target as HTMLSelectElement).value as NewsScope);
  }

  protected setImportant(event: Event): void {
    this.set('important', (event.target as HTMLInputElement).checked);
  }

  /** What is wrong with the draft before the service says it, or null. */
  private problem(d: NewsDraft): string | null {
    if (!d.title.trim()) {
      return 'Bitte eine Überschrift eintragen.';
    }
    if (!docHasContent(d.content)) {
      return 'Bitte einen Text eingeben.';
    }
    if (!d.date) {
      return 'Bitte den Zeitraum wählen.';
    }
    return null;
  }

  protected async save(thenRelease = false): Promise<void> {
    const d = this.draft();
    if (!d) {
      return;
    }
    const problem = this.problem(d);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    let saved: NewsPost | null = null;
    const done = await this.action.run(async () => {
      saved = await this.api.save(d);
      this.posts.set(await this.api.mine());
    }, thenRelease ? null : 'Der Beitrag ist gespeichert.');
    if (done && saved) {
      const post: NewsPost = saved;
      if (thenRelease && post.status !== 'published') {
        this.draft.set({ ...d, id: post.id });
        this.releasing.set({ id: post.id, notify: d.important });
      } else {
        this.draft.set(null);
      }
    }
  }

  protected askRelease(post: NewsPost): void {
    this.action.clear();
    this.releasing.set({ id: post.id, notify: post.important });
  }

  protected setNotify(event: Event): void {
    const notify = (event.target as HTMLInputElement).checked;
    this.releasing.update((r) => (r ? { ...r, notify } : r));
  }

  protected async release(): Promise<void> {
    const r = this.releasing();
    if (!r) {
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.publish(r.id, r.notify);
      this.posts.set(await this.api.mine());
    }, r.notify ? 'Der Beitrag ist für alle freigegeben, alle werden benachrichtigt.' : 'Der Beitrag ist für alle freigegeben.');
    if (done) {
      this.releasing.set(null);
      this.draft.set(null);
    }
  }

  protected async withdraw(post: NewsPost): Promise<void> {
    await this.action.run(async () => {
      await this.api.withdraw(post.id);
      this.posts.set(await this.api.mine());
    }, 'Der Beitrag ist wieder ein Entwurf und für niemanden mehr sichtbar.');
  }

  protected askDelete(post: NewsPost): void {
    this.deleting.set(post.id);
  }

  protected async remove(): Promise<void> {
    const id = this.deleting();
    if (!id) {
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.remove(id);
      this.posts.set(await this.api.mine());
    }, 'Der Beitrag ist gelöscht.');
    if (done) {
      this.deleting.set(null);
      if (this.draft()?.id === id) {
        this.draft.set(null);
      }
    }
  }
}
