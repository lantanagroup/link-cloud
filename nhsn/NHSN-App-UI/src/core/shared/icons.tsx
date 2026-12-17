import type {IconBaseProps} from 'react-icons';

/** "Opens the help drawer" glyph for Learn more chips, taken from the design. Drawn with `currentColor`. */
export function DrawerLinkIcon({size = 24, ...rest}: IconBaseProps) {
  return (
    <svg
      xmlns="http://www.w3.org/2000/svg"
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      {...(rest as object)}>
      <path
        d="M21 3H3C2.175 3 1.5 3.675 1.5 4.5V19.5C1.5 20.325 2.175 21 3 21H21C21.825 21 22.5 20.325 22.5 19.5V4.5C22.5 3.675 21.825 3 21 3ZM21 19.5H9V12.75H16.65L13.95 15.45L15 16.5L19.5 12L15 7.5L13.95 8.55L16.65 11.25H9V4.5H21V19.5Z"
        fill="currentColor"
      />
    </svg>
  );
}
