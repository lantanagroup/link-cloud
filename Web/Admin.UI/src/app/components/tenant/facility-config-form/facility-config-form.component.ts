import { Component, EventEmitter, Input, OnChanges, OnInit, Output, SimpleChanges } from '@angular/core';

import {
    AbstractControl,
  FormControl,
  FormGroup,
  FormsModule,
  ReactiveFormsModule,
  ValidatorFn,
  Validators
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import {MatSnackBar, MatSnackBarModule} from '@angular/material/snack-bar';
import {IFacilityConfigModel} from 'src/app/interfaces/tenant/facility-config-model.interface';
import {IVendorVersion} from 'src/app/interfaces/tenant/vendor-interface';
import { IEntityCreatedResponse } from 'src/app/interfaces/entity-created-response.model';
import { FormMode } from 'src/app/models/FormMode.enum';
import { ENTER, COMMA } from '@angular/cdk/keycodes';
import { TenantService } from 'src/app/services/gateway/tenant/tenant.service';
import { MatToolbarModule } from '@angular/material/toolbar';
import {MatSelectModule} from "@angular/material/select";
import {MatCardModule} from "@angular/material/card";
import {MatTabsModule} from "@angular/material/tabs";
import {MatExpansionModule} from "@angular/material/expansion";
import {MatProgressSpinnerModule} from "@angular/material/progress-spinner";
import * as moment from 'moment-timezone';
import {ScheduledReportsValidator} from "../../validators/ScheduledReportsValidator";
import {MeasureDefinitionService} from "../../../services/gateway/measure-definition/measure.service";
import { AppConfig, AppConfigService } from '../../../services/app-config.service';
import { DmrpStatusService } from '../../../services/gateway/dmrp/dmrp-status.service';
import { firstValueFrom } from 'rxjs';

export function facilityIdConditionalValidator(allowAlphaNumeric: boolean): ValidatorFn {
  return (control: AbstractControl) => {
    const value = control.value;
    if (allowAlphaNumeric) {
      const valid = /^[a-zA-Z0-9-]+$/.test(value);
      return valid ? null : { invalidFacilityId: 'Facility ID must be alphanumeric plus hyphens only.' };
    } else {
      const valid = /^[0-9]{5}$/.test(value);
      return valid ? null : { invalidFacilityId: 'Facility ID must be a valid NHSN ORG ID (5 numbers).' };
    }
  };
}

@Component({
  selector: 'app-facility-config-form',
  standalone: true,
  imports: [
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatChipsModule,
    MatSelectModule,
    MatSlideToggleModule,
    ReactiveFormsModule,
    MatSnackBarModule,
    MatToolbarModule,
    FormsModule,
    ReactiveFormsModule,
    MatFormFieldModule,
    MatSnackBarModule,
    FormsModule,
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatToolbarModule,
    MatCardModule,
    MatTabsModule,
    MatButtonModule,
    MatIconModule,
    MatExpansionModule,
    MatProgressSpinnerModule
],
  templateUrl: './facility-config-form.component.html',
  styleUrls: ['./facility-config-form.component.scss']
})
export class FacilityConfigFormComponent implements OnInit, OnChanges {

  @Input() item!: IFacilityConfigModel;

  private _viewOnly: boolean = false;
  @Input()
  set viewOnly(v: boolean) { if (v !== null) this._viewOnly = v; }
  get viewOnly() { return this._viewOnly; }

  @Output() formValueChanged = new EventEmitter<boolean>();

  @Output() submittedConfiguration = new EventEmitter<IEntityCreatedResponse>();

  timezones: string[] = moment.tz.names();
  vendors: IVendorVersion[] = [];

  formMode!: FormMode;
  facilityConfigForm!: FormGroup;
  addOnBlur = true;
  readonly separatorKeysCodes = [ENTER, COMMA] as const;

  reportTypes: string[] = [];

  appConfig?: AppConfig;

  /**
   * Tenant's DMRP:Enabled, read from api/dmrp/dmrp-status. When DMRP is enabled a facility's schedule
   * comes from its DMRP reporting plans, and the Tenant API refuses a schedule in the request unless the
   * Mock DMRP API is switched on.
   *
   * Off until Tenant answers, and off if it cannot be asked: the form then asks for a schedule, which
   * Tenant refuses loudly if DMRP is in fact on, rather than quietly creating a facility that reports
   * nothing.
   */
  dmrpEnabled = false;

  /**
   * True when Tenant writes the facility's selected reports through to the Mock DMRP API as its
   * enrollment, so the pickers stay editable even with DMRP enabled.
   */
  mockDmrpEnabled = false;

  /**
   * The report pickers are shown and their selections sent with DMRP off, or with DMRP on when the
   * selections are written through to the Mock DMRP API.
   */
  get showReportPickers(): boolean {
    return !this.dmrpEnabled || this.mockDmrpEnabled;
  }

  constructor(
    private snackBar: MatSnackBar,
    private tenantService: TenantService,
    private measureDefinitionConfigurationService: MeasureDefinitionService,
    private appConfigService: AppConfigService,
    private dmrpStatusService: DmrpStatusService) { }

  compareReportTypes(object1: any, object2: any) {
    return (object1 && object2) && object1 === object2;
  }

  compareVendors(vendor1: IVendorVersion | null, vendor2: IVendorVersion | null): boolean {
    return vendor1?.id === vendor2?.id;
  }

  async ngOnInit(): Promise<void> {


    this.appConfig = await this.appConfigService.loadConfig();

    const dmrpStatus = await firstValueFrom(this.dmrpStatusService.getStatus());
    this.dmrpEnabled = dmrpStatus.dmrpEnabled;
    this.mockDmrpEnabled = dmrpStatus.mockDmrpEnabled;

    this.facilityConfigForm = new FormGroup(
      {
        facilityId: new FormControl('', [Validators.required, facilityIdConditionalValidator(this.appConfig?.allowAlphaNumericFacilityId ?? true)]),
        facilityName: new FormControl('', Validators.required),
        nhsnOrgId: new FormControl('', Validators.pattern(/^[0-9]{5}$/)),
        timeZone: new FormControl('', Validators.required),
        vendor: new FormControl<IVendorVersion | null>(null),
        monthlyReports: new FormControl([]),
        dailyReports: new FormControl([]),
        weeklyReports: new FormControl([]),
      },
      { validators: ScheduledReportsValidator() } // Apply the custom validator to the entire FormGroup
    );

    this.tenantService.getVendorVersions().subscribe({
      next: (vendors) => {
        this.vendors = vendors;
        this.setVendorFromItem();
      },
      error: (err) => {
        this.submittedConfiguration.emit({id: '', message: err.message});
      }
    });

    this.measureDefinitionConfigurationService.getMeasureDefinitionConfigurations().subscribe(
      {
        next: (response) => {
          this.reportTypes = response.map(model => model.id);
        },
        error: (err) => {
          this.submittedConfiguration.emit({id: '', message: err.message});
        }
      });

    if(this.item) {
      this.formMode = FormMode.Edit;

      //set form values
      this.facilityIdControl.setValue(this.item.facilityId);
      this.facilityIdControl.updateValueAndValidity();

      this.facilityNameControl.setValue(this.item.facilityName);
      this.facilityNameControl.updateValueAndValidity();

      this.nhsnOrgIdControl.setValue(this.item.nhsnOrgId ?? '');
      this.nhsnOrgIdControl.updateValueAndValidity();

      this.timeZoneControl.setValue(this.item.timeZone);
      this.timeZoneControl.updateValueAndValidity();

      this.setVendorFromItem();

      this.monthlyReportsControl.setValue(this.item.scheduledReports.monthly);
      this.monthlyReportsControl.updateValueAndValidity();

      this.weeklyReportsControl.setValue(this.item.scheduledReports.weekly);
      this.weeklyReportsControl.updateValueAndValidity();

      this.dailyReportsControl.setValue(this.item.scheduledReports.daily);
      this.dailyReportsControl.updateValueAndValidity();

    }
    else {
      this.formMode = FormMode.Create;
    }

    // toggle view
    this.toggleViewOnly(this.viewOnly);

    this.facilityConfigForm.valueChanges.subscribe(() => {
      this.formValueChanged.emit(this.facilityConfigForm.invalid);
    });

    this.formValueChanged.emit(this.facilityConfigForm.invalid);
  }

  ngOnChanges(changes: SimpleChanges) {

    if (!this.facilityConfigForm) return;

    if (changes['item'] && changes['item'].currentValue) {
      this.facilityIdControl.setValue(this.item.facilityId);
      this.facilityIdControl.updateValueAndValidity();

      this.facilityNameControl.setValue(this.item.facilityName);
      this.facilityNameControl.updateValueAndValidity();

      this.nhsnOrgIdControl.setValue(this.item.nhsnOrgId ?? '');
      this.nhsnOrgIdControl.updateValueAndValidity();

      this.timeZoneControl.setValue(this.item.timeZone);
      this.timeZoneControl.updateValueAndValidity();

      this.setVendorFromItem();

      this.monthlyReportsControl.setValue(this.item.scheduledReports.monthly)
      this.monthlyReportsControl.updateValueAndValidity();

      this.weeklyReportsControl.setValue(this.item.scheduledReports.weekly);
      this.weeklyReportsControl.updateValueAndValidity();

      this.dailyReportsControl.setValue(this.item.scheduledReports.daily);
      this.dailyReportsControl.updateValueAndValidity();

      // toggle view
      this.toggleViewOnly(this.viewOnly);
    }
  }

  toggleViewOnly(viewOnly: boolean) {

    if (viewOnly) {
      this.facilityIdControl.disable();
      this.facilityNameControl.disable();
      this.nhsnOrgIdControl.disable();
      this.timeZoneControl.disable();
      this.vendorControl.disable();
      this.monthlyReportsControl.disable();
      this.weeklyReportsControl.disable();
      this.dailyReportsControl.disable();
    } else {
      this.facilityIdControl.enable();
      this.facilityNameControl.enable();
      this.nhsnOrgIdControl.enable();
      this.timeZoneControl.enable();
      this.vendorControl.enable();
      this.monthlyReportsControl.enable();
      this.weeklyReportsControl.enable();
      this.dailyReportsControl.enable();
    }
  }

  //Form Mode enum getter
  get FormMode(): typeof FormMode {
    return FormMode;
  }

  //form control getters
  get facilityIdControl(): FormControl {
    return this.facilityConfigForm.get('facilityId') as FormControl;
  }

  get facilityNameControl(): FormControl {
    return this.facilityConfigForm.get('facilityName') as FormControl;
  }

  get nhsnOrgIdControl(): FormControl {
    return this.facilityConfigForm.get('nhsnOrgId') as FormControl;
  }

  get timeZoneControl(): FormControl {
    return this.facilityConfigForm.get('timeZone') as FormControl;
  }

  get vendorControl(): FormControl {
    return this.facilityConfigForm.get('vendor') as FormControl;
  }

  get monthlyReportsControl(): FormControl {
    return this.facilityConfigForm.get('monthlyReports') as FormControl;
  }

  get weeklyReportsControl(): FormControl {
    return this.facilityConfigForm.get('weeklyReports') as FormControl;
  }

  get dailyReportsControl(): FormControl {
    return this.facilityConfigForm.get('dailyReports') as FormControl;
  }

  private setVendorFromItem(): void {
    const vendorVersionId = this.item?.vendorVersionId;
    const vendor = this.vendors.find(candidate => candidate.id === vendorVersionId) ?? null;

    this.vendorControl.setValue(vendor);
    this.vendorControl.updateValueAndValidity();
  }

  clearFacilityId(): void {
    this.facilityIdControl.setValue('');
    this.facilityIdControl.updateValueAndValidity();
  }

  clearNhsnOrgId(): void {
    this.nhsnOrgIdControl.setValue('');
    this.nhsnOrgIdControl.updateValueAndValidity();
  }

  clearFacilityName(): void {
    this.facilityNameControl.setValue('');
    this.facilityNameControl.updateValueAndValidity();
  }

  get reportsNotUniqueError(): string | null {
    return this.facilityConfigForm.errors?.['reportsNotUnique'] || null;
  }

  submitConfiguration(): void {
    if(this.facilityConfigForm.valid) {

      // With DMRP enabled and no Mock DMRP API the schedule is derived from the facility's reporting
      // plans, and the Tenant API refuses a request that carries one. The block itself still has to be
      // sent: its three arrays are not nullable, so leaving it out fails model binding before the API
      // sees it. Editing an existing facility loads its stored schedule into these controls, so the
      // arrays are emptied here rather than relying on the controls being untouched.
      const sendSelection = this.showReportPickers;
      let monthlyReports : string[] = sendSelection ? (this.monthlyReportsControl.value ?? []) : [];
      let weeklyReports : string[] = sendSelection ? (this.weeklyReportsControl.value ?? []) : [];
      let dailyReports : string[] = sendSelection ? (this.dailyReportsControl.value ?? []) : [];
      let scheduledReports: { daily: string[], monthly: string[], weekly: string[] } = {"daily": dailyReports, "monthly": monthlyReports, "weekly": weeklyReports};

      if(this.formMode == FormMode.Create) {
        this.tenantService.createFacility(
          this.facilityIdControl.value,
          this.facilityNameControl.value,
          this.timeZoneControl.value,
          scheduledReports,
          this.vendorControl.value,
          this.nhsnOrgIdControl.value
        ).subscribe({
          next: (response) => {
            if (response) {
              this.submittedConfiguration.emit({id: response.id, message: "Facility Created"});
            }
          },
          error: (err) => {
            this.submittedConfiguration.emit({id: "", message: err.message});
          }
        });
      }
      else if(this.formMode == FormMode.Edit) {
        this.tenantService.updateFacility(
          this.item.id ?? '',
          this.facilityIdControl.value,
          this.facilityNameControl.value,
          this.timeZoneControl.value,
          scheduledReports,
          this.vendorControl.value,
          this.nhsnOrgIdControl.value
        ).subscribe( {
          next: (response) => {
            this.submittedConfiguration.emit({id:  this.item.id ?? '', message: "Facility Updated"});
          },
          error: (err) => {
            this.submittedConfiguration.emit({id: this.item.id ?? '', message: err.message});
          }
        });
      }
    }
    else {
      this.snackBar.open(`Invalid form, please check for errors.`, '', {
        duration: 3500,
        panelClass: 'error-snackbar',
        horizontalPosition: 'end',
        verticalPosition: 'top'
      });
    }
  }
}
