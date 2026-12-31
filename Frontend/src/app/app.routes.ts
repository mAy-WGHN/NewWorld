import { Type } from '@angular/core';
import { Routes } from '@angular/router';
import { authGuard, loginGuard, privilegeGuard, visibleAreaGuard } from './core/auth/guards';
import { ALL_ITEMS, MANAGE_ITEMS, MANAGE_REQUIRES } from './core/nav/nav-items';
import { HomePage } from './features/home/home.page';
import { Shell } from './layout/shell';
import { AreasPage } from './pages/areas/areas';
import { FavoritesPage } from './pages/areas/favorites';
import { LoginPage } from './pages/login/login';
import { ForbiddenPage } from './pages/placeholder/forbidden';
import { PlaceholderPage } from './pages/placeholder/placeholder';

/** Areas that are built; they replace the placeholder of the same path. Loaded on demand. */
const builtAreas: Record<string, () => Promise<Type<unknown>>> = {
  absences: () => import('./features/absences/absences.page').then((m) => m.AbsencesPage),
  appointments: () => import('./features/agenda/appointments.page').then((m) => m.AppointmentsPage),
  'employee-card': () => import('./features/employee-card/employee-card.page').then((m) => m.EmployeeCardPage),
  'team-absences': () => import('./features/team-absences/team-absences.page').then((m) => m.TeamAbsencesPage),
  faq: () => import('./features/faq/faq.page').then((m) => m.FaqPage),
  roster: () => import('./features/roster/roster.page').then((m) => m.RosterPage),
  'roster-manage': () => import('./features/roster/roster-manage.page').then((m) => m.RosterManagePage),
  'team-sickness': () => import('./features/team-sickness/team-sickness.page').then((m) => m.TeamSicknessPage),
  statistics:() => import('./features/statistics/statistics-hub.page').then((m) => m.StatisticsHubPage),
  employees: () => import('./features/employees/employees.page').then((m) => m.EmployeesPage),
  'admin/hr': () => import('./features/admin-hr/admin-hr.page').then((m) => m.AdminHrPage),
  'admin/access': () => import('./features/admin-access/admin-access.page').then((m) => m.AdminAccessPage),
  'admin/templates': () => import('./features/notification-templates/template.page').then((m) => m.TemplatePage),
  'admin/navigation': () => import('./features/navigation-admin/navigation-admin.page').then((m) => m.NavigationAdminPage),
  'admin/audit': () => import('./features/audit/audit.page').then((m) => m.AuditPage),
  'sick-notes': () => import('./features/sick-note-review/sick-note-review.page').then((m) => m.SickNoteReviewPage),
  'my-sick-notes': () => import('./features/sick-notes/sick-notes.page').then((m) => m.SickNotesPage),
  'my-vacation': () => import('./features/vacation/vacation.page').then((m) => m.VacationPage),
  reports: () => import('./features/reports/reports.page').then((m) => m.ReportsPage),
  approvals: () => import('./features/approvals/approvals.page').then((m) => m.ApprovalsPage),
  notifications: () => import('./features/notifications/notifications.page').then((m) => m.NotificationsPage),
  'time-month': () => import('./features/time-month/time-month.page').then((m) => m.TimeMonthPage),
  'working-time': () => import('./features/working-time/working-time.page').then((m) => m.WorkingTimePage),
  'report-issue': () => import('./features/report-issue/report-issue.page').then((m) => m.ReportIssuePage),
  logbook: () => import('./features/logbook/logbook.page').then((m) => m.LogbookPage),
  'store-folders': () => import('./features/store-folders/store-folders.page').then((m) => m.StoreFoldersPage),
  tasks: () => import('./features/checklists/tasks.page').then((m) => m.TasksPage),
  checklists: () => import('./features/checklists/checklists.page').then((m) => m.ChecklistsPage),
  'office-hours': () => import('./features/office-hours/office-hours.page').then((m) => m.OfficeHoursPage),
  news: () => import('./features/news/news.page').then((m) => m.NewsPage),
  'news-write': () => import('./features/news/news-write.page').then((m) => m.NewsWritePage),
  trainings: () => import('./features/trainings/trainings.page').then((m) => m.TrainingsPage),
  'trainings-manage': () => import('./features/trainings/trainings-manage.page').then((m) => m.TrainingsManagePage),
  'it-check': () => import('./features/it-check/it-check.page').then((m) => m.ItCheckPage),
  'it-check/manage': () => import('./features/it-check/it-check-manage.page').then((m) => m.ItCheckManagePage),
  'admin/office-hours': () => import('./features/office-hours/office-hours-admin.page').then((m) => m.OfficeHoursAdminPage),
  quiz: () => import('./features/quiz/quiz.page').then((m) => m.QuizPage),
  'quiz-manage': () => import('./features/quiz/quiz-manage.page').then((m) => m.QuizManagePage),
  'cash-registers': () => import('./features/cash-registers/cash-registers.page').then((m) => m.CashRegistersPage),
  closing: () => import('./features/closing/closing.page').then((m) => m.ClosingPage),
  'store-check': () => import('./features/store-check/store-check.page').then((m) => m.StoreCheckPage),
  'store-check-manage': () => import('./features/store-check/store-check-manage.page').then((m) => m.StoreCheckManagePage),
  'store-keys': () => import('./features/store-keys/store-keys.page').then((m) => m.StoreKeysPage),
  expenses: () => import('./features/expenses/expenses.page').then((m) => m.ExpensesPage),
  'expense-lists': () => import('./features/expenses/expense-lists.page').then((m) => m.ExpenseListsPage),
  'store-registers': () => import('./features/store-registers/store-registers.page').then((m) => m.StoreRegistersPage),
  'closing-manage': () => import('./features/closing/closing-manage.page').then((m) => m.ClosingManagePage),
  'change-counts': () => import('./features/change-counts/change-counts.page').then((m) => m.ChangeCountsPage),
  'lottery-stocks': () => import('./features/lottery-stocks/lottery-stocks.page').then((m) => m.LotteryStocksPage),
  'money-counts': () => import('./features/money-counts/money-counts.page').then((m) => m.MoneyCountsPage),
  'admin/logbook': () => import('./features/logbook/logbook-admin.page').then((m) => m.LogbookAdminPage),
};

/** Every area of the navigation is a placeholder page until it is built; the privilege guard applies to both. */
const areaRoutes: Routes = ALL_ITEMS.filter((item) => item.path !== 'manage').map((item) => {
  const load = builtAreas[item.path];
  return {
    path: item.path,
    ...(load ? { loadComponent: load } : { component: PlaceholderPage }),
    canActivate: [privilegeGuard, visibleAreaGuard],
    title: item.label,
    data: { requires: item.requires, title: item.label, about: item.about },
  };
});

/**
 * "Verwalten" (decision 60): one menu entry with a sub-navigation; the areas inside are children of it and keep their own privileges. The old addresses of these areas
 * still work and lead to the new ones.
 */
const manageRoutes: Routes = [
  {
    path: 'manage',
    loadComponent: () => import('./features/manage/manage-shell.page').then((m) => m.ManageShellPage),
    canActivate: [privilegeGuard, visibleAreaGuard],
    title: 'Verwalten',
    data: { requires: MANAGE_REQUIRES, title: 'Verwalten' },
    children: [
      { path: '', loadComponent: () => import('./features/manage/manage-landing.page').then((m) => m.ManageLandingPage), title: 'Verwalten' },
      ...MANAGE_ITEMS.map((item) => ({
        path: item.path.slice('manage/'.length),
        loadComponent: builtAreas[item.legacy],
        canActivate: [privilegeGuard],
        title: item.label,
        data: { requires: item.requires, title: item.label, about: item.about },
      })),
    ],
  },
  ...MANAGE_ITEMS.map((item) => ({ path: item.legacy, redirectTo: '/' + item.path, pathMatch: 'full' as const })),
];

export const routes: Routes = [
  { path: 'login', component: LoginPage, canActivate: [loginGuard], title: 'Anmelden' },
  {
    path: '',
    component: Shell,
    canActivate: [authGuard],
    children: [
      { path: '', component: HomePage, title: 'Startseite' },
      { path: 'areas', component: AreasPage, title: 'Alle Bereiche' },
      { path: 'favorites', component: FavoritesPage, title: 'Favoriten' },
      { path: 'settings', loadComponent: () => import('./features/settings/settings.page').then((m) => m.SettingsPage), title: 'Einstellungen' },
      ...areaRoutes,
      ...manageRoutes,
      {
        path: 'logbook/reports/:id',
        loadComponent: () => import('./features/logbook/logbook-detail.page').then((m) => m.LogbookDetailPage),
        canActivate: [privilegeGuard],
        title: 'Wochenbericht',
        data: { requires: ['logbook:write', 'logbook:review'], title: 'Wochenbericht' },
      },
      { path: 'step-up/done', loadComponent: () => import('./pages/step-up/step-up-done').then((m) => m.StepUpDonePage), title: 'Bestätigung mit Microsoft' },
      { path: 'forbidden', component: ForbiddenPage, title: 'Kein Zugriff' },
    ],
  },
  { path: '**', redirectTo: '' },
];
