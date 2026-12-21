import { MatSnackBar, MatSnackBarRef, TextOnlySnackBar } from '@angular/material/snack-bar';

/**
 * A short note at the bottom of the screen that goes away by itself: "Removed patient-name", "Saved
 * birthdate-present". For telling someone an action worked, not for errors they must act on.
 *
 * Its look (dark, rounded, 15px) is the `.app-toast` block in styles/toast.scss, global because the
 * snack bar is drawn in an overlay at the end of <body>.
 */
export function showToast(snackBar: MatSnackBar, message: string, duration = 3500): MatSnackBarRef<TextOnlySnackBar> {
  return snackBar.open(message, undefined, {
    duration,
    panelClass: 'app-toast',
    horizontalPosition: 'center',
    verticalPosition: 'bottom',
    politeness: 'polite'
  });
}
