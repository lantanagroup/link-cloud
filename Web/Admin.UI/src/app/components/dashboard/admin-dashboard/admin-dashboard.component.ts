import {Component, OnDestroy, OnInit} from '@angular/core';
import {UserProfileService} from '../../../services/user-profile.service';
import {Router, RouterLink} from "@angular/router";
import {MatIconModule} from '@angular/material/icon';
import {Subscription} from 'rxjs';
import {ReportService} from '../../../services/gateway/report/report.service';

@Component({
  selector: 'app-admin-dashboard',
  standalone: true,
  imports: [RouterLink, MatIconModule],
  templateUrl: './admin-dashboard.component.html',
  styleUrls: ['./admin-dashboard.component.css']
})
export class AdminDashboardComponent implements OnInit, OnDestroy {

  private name: string | undefined;
  private stuckReportSubscription: Subscription | undefined;

  /** How many reports are stuck. The warning shows only while this is above zero. */
  stuckReportCount = 0;

  constructor(
    private userProfileService: UserProfileService,
    private router: Router,
    private reportService: ReportService) {
  }

  async ngOnInit(): Promise<void> {
    const returnUrl = sessionStorage.getItem('returnUrl');
    if (returnUrl) {
      sessionStorage.removeItem('returnUrl'); // prevent loops
      await this.router.navigateByUrl(returnUrl);
      return;
    }

    // Started before the profile is awaited, so neither waits for the other.
    this.loadStuckReportCount();

    try {
      const profile = await this.userProfileService.getProfile();
      this.name = profile?.firstName || profile?.lastName ? `${profile.firstName ?? ''} ${profile.lastName ?? ''}`.trim() : '';
    } catch (error) {
      console.error('Failed to fetch user profile:', error);
    }
  }

  ngOnDestroy(): void {
    this.stuckReportSubscription?.unsubscribe();
  }

  // The count is read on every visit and is never acknowledged: the warning goes away by itself once
  // no report is stuck. An outage or a server error shows no warning and no error, because this is the
  // landing page. A 401 or 403 never gets here as a quiet failure: the error interceptor sends the user
  // to /login or /unauthorized, as it does for every other request.
  private loadStuckReportCount(): void {
    this.stuckReportSubscription = this.reportService.countStuckReports().subscribe({
      next: count => this.stuckReportCount = count,
      error: () => this.stuckReportCount = 0
    });
  }

  get myName() {
    return this.name;
  }
}
