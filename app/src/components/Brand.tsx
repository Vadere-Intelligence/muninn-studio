import * as React from 'react';

// Brand kit v2.1 (docs/brand): raven + film strip isotype and the custom wordmark lettering, as inline paths so they follow the theme.
const RAVEN = 'M8 16 C16 5 31 3 39 11 C49 11 56 15 59 22 C47 19 40 22 37 29 C34 36 39 41 45 47 C32 44 19 39 11 31 C14 25 19 20 24 17 C18 18 13 20 8 23 Z';
const RAVEN_EYE = 'M33 12 Q37 11 40 14 Q36 17 33 12 Z';
const STRIP = 'M13 25 C0 38 14 49 29 53 C40 56 49 56 56 61 C51 49 39 47 27 43 C15 39 9 33 13 25 Z';
const STRIP_HOLES = 'M12 35 L16 39 L13 43 L9 39 Z M21 44 L27 47 L25 51 L19 48 Z M33 49 L40 51 L38 55 L31 53 Z';
const WORDMARK =
  'M314 772 H351 V787 C366 765 408 761 431 791 C452 760 495 763 516 787 C526 799 531 815 531 837 V910 H493 V833 C493 814 483 805 469 805 C454 805 442 817 442 835 V910 H404 V833 C404 815 393 805 379 805 C363 805 351 818 351 836 V910 H314 Z M547 772 H585 V845 C585 865 596 877 613 877 C631 877 641 865 641 845 V772 H679 V851 C679 891 653 914 613 914 C573 914 547 891 547 851 Z M698 772 H735 V788 C750 765 788 763 809 784 C822 796 829 813 829 838 V910 H791 V838 C791 816 781 805 765 805 C748 805 735 818 735 838 V910 H698 Z M847 772 H885 V910 H847 Z M843 739 C843 728 853 720 865 720 C878 720 888 728 888 739 C888 750 878 758 865 758 C853 758 843 750 843 739 Z M908 772 H945 V788 C960 765 998 763 1019 784 C1032 796 1039 813 1039 838 V910 H1001 V838 C1001 816 991 805 975 805 C958 805 945 818 945 838 V910 H908 Z M1070 772 H1107 V788 C1122 765 1160 763 1181 784 C1194 796 1201 813 1201 838 V910 H1163 V838 C1163 816 1153 805 1137 805 C1120 805 1107 818 1107 838 V910 H1070 Z';

/** The isotype: micro variant (no perforations) up to 32 px, medium variant above. */
export function Isotype({ size = 28, className }: { size?: number; className?: string }): React.JSX.Element {
  const detailed = size > 32;
  return (
    <svg width={size} height={size} viewBox="0 0 64 64" aria-hidden="true" className={className}>
      <path fill="var(--brand-ink)" fillRule="evenodd" d={detailed ? `${RAVEN} ${RAVEN_EYE}` : RAVEN} />
      <path fill="var(--brand-strip)" fillRule="evenodd" d={detailed ? `${STRIP} ${STRIP_HOLES}` : STRIP} />
    </svg>
  );
}

/** Logo: isotype and the name's lettering. The name stays readable to assistive tech through the label. */
export function Brand({ className, size = 32 }: { className?: string; size?: number }): React.JSX.Element {
  const textHeight = Math.round(size * 0.62);
  return (
    <div className={`flex items-center gap-3 ${className ?? ''}`} role="img" aria-label="Muninn">
      <Isotype size={size} />
      <svg height={textHeight} viewBox="0 0 910 200" aria-hidden="true" style={{ width: (textHeight * 910) / 200 }}>
        <g transform="translate(-310 -720)">
          <path fill="var(--brand-ink)" fillRule="evenodd" d={WORDMARK} />
        </g>
      </svg>
    </div>
  );
}
