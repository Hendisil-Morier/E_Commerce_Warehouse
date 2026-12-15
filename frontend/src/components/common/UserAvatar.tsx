import React, { useState } from "react";
import { resolveAssetUrl } from "@/utils/formatters";

export interface UserAvatarProps {
  src?: string | null;
  name?: string | null;
  size?: number;
  rounded?: "full" | "md" | "sm";
  backgroundColor?: string;
  color?: string;
  border?: string;
  fontSize?: number | string;
  className?: string;
  style?: React.CSSProperties;
  alt?: string;
}

function getUserInitials(fullName: string | null | undefined, fallback = "U"): string {
  if (!fullName?.trim()) return fallback;
  const parts = fullName.trim().split(/\s+/);
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase();
}

const RADIUS_MAP: Record<NonNullable<UserAvatarProps["rounded"]>, string> = {
  full: "50%",
  md: "10px",
  sm: "var(--radius-sm, 6px)",
};

export const UserAvatar: React.FC<UserAvatarProps> = ({
  src,
  name,
  size = 40,
  rounded = "full",
  backgroundColor = "var(--color-forest-900, #06382e)",
  color = "#ffffff",
  border,
  fontSize,
  className,
  style,
  alt,
}) => {
  const resolvedSrc = resolveAssetUrl(src);
  const [failedSrc, setFailedSrc] = useState<string | null>(null);
  const showImage = Boolean(resolvedSrc) && failedSrc !== resolvedSrc;
  const computedFontSize = fontSize ?? Math.max(11, Math.round(size * 0.36));

  return (
    <span
      className={className}
      style={{
        width: `${size}px`,
        height: `${size}px`,
        borderRadius: RADIUS_MAP[rounded],
        backgroundColor,
        color,
        border,
        fontSize: computedFontSize,
        fontWeight: 700,
        display: "inline-flex",
        alignItems: "center",
        justifyContent: "center",
        overflow: "hidden",
        flexShrink: 0,
        lineHeight: 1,
        userSelect: "none",
        ...style,
      }}
    >
      {showImage ? (
        <img
          src={resolvedSrc}
          alt={alt ?? (name ? `Ảnh đại diện của ${name}` : "Ảnh đại diện")}
          onError={() => setFailedSrc(resolvedSrc)}
          style={{
            width: "100%",
            height: "100%",
            objectFit: "cover",
            display: "block",
          }}
        />
      ) : (
        getUserInitials(name)
      )}
    </span>
  );
};
