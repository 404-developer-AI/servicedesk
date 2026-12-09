import { cn } from "@/lib/utils";

/// Small segmented choice for Profile → Ticket list groups (2–3 options).
export function ModeToggle<T extends string>({
  value,
  options,
  onChange,
  label,
  disabled,
}: {
  value: T;
  options: { value: T; label: string }[];
  onChange: (value: T) => void;
  label: string;
  disabled?: boolean;
}) {
  return (
    <div
      role="group"
      aria-label={label}
      className="sd-mode-toggle inline-flex shrink-0 rounded-md border border-glass-strong bg-glass p-0.5 text-xs"
    >
      {options.map((o) => {
        const on = o.value === value;
        return (
          <button
            key={o.value}
            type="button"
            aria-pressed={on}
            disabled={disabled}
            onClick={() => !on && onChange(o.value)}
            className={cn(
              "rounded px-2.5 py-1 font-medium transition-colors disabled:cursor-not-allowed disabled:opacity-50",
              on ? "bg-primary text-primary-foreground" : "text-muted-foreground hover:bg-glass-hover hover:text-foreground",
            )}
          >
            {o.label}
          </button>
        );
      })}
    </div>
  );
}
