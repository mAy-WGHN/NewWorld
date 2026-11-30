import { Component, computed, inject, signal } from '@angular/core';
import { todayIso } from '../../core/dates';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { FaqContentView } from '../faq/faq-content-view';
import { NewsApi, NewsPeriod, NewsPost, NewsScope, NewsUnreadService, SCOPES, formatDay, periodLabel, periodStart, shiftPeriod } from './news.api';

/**
 * "Kurier": what the Head Office has to say for the day, the week or the month. Three tabs, back and forward through the periods, "Heute" jumps to the running
 * one. Important posts come first. Showing a post marks it as read (the marks in the navigation count down); the posts stay marked "Neu" on the screen until
 * it is left, so nothing flickers away while it is read.
 */
@Component({
  selector: 'app-news',
  imports: [...PAGE_UI, FaqContentView],
  templateUrl: './news.page.html',
})
export class NewsPage {
  private readonly api = inject(NewsApi);
  private readonly unread = inject(NewsUnreadService);

  protected readonly action = new ActionState();
  protected readonly scopes = SCOPES;
  protected readonly scope = signal<NewsScope>('day');
  /** Any day of the period on show. */
  protected readonly date = signal(todayIso());
  protected readonly period = signal<NewsPeriod | null>(null);

  protected readonly start = computed(() => periodStart(this.scope(), this.date()));
  protected readonly isCurrent = computed(() => this.start() === periodStart(this.scope(), todayIso()));
  protected readonly title = computed(() => {
    const p = this.period();
    return p ? periodLabel(p.scope, p.start, p.end) : '';
  });
  /** The day it was released (local), or the first day of its period. */
  protected postDate(post: NewsPost): string {
    return formatDay(post.publishedAt ? todayIso(new Date(post.publishedAt)) : post.periodStart);
  }

  constructor() {
    void this.load();
  }

  protected async open(scope: NewsScope): Promise<void> {
    this.scope.set(scope);
    this.date.set(todayIso());
    await this.load();
  }

  protected async go(delta: number): Promise<void> {
    this.date.set(shiftPeriod(this.scope(), this.date(), delta));
    await this.load();
  }

  protected async today(): Promise<void> {
    this.date.set(todayIso());
    await this.load();
  }

  private async load(): Promise<void> {
    this.period.set(null);
    const scope = this.scope();
    const date = this.date();
    await this.action.run(async () => {
      const period = await this.api.period(scope, date);
      if (scope !== this.scope() || date !== this.date()) {
        return; // the person went on while this was loading
      }
      this.period.set(period);
      const unread = period.posts.filter((p) => !p.read).map((p) => p.id);
      if (unread.length > 0) {
        await this.api.markRead(unread);
        await this.unread.refresh();
      }
    });
  }
}
