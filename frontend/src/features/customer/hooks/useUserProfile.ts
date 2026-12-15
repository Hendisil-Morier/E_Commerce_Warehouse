import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { authService } from "@/services/authService";
import { userProfileService } from "@/services/userProfile.service";
import { useAuthStore } from "@/stores/authStore";
import type {
  ChangePasswordRequest,
  UpdateProfileRequest,
  UserProfileDto,
} from "@/types/userProfile";

export const USER_PROFILE_QUERY_KEYS = {
  me: ["user", "me"] as const,
};

function syncProfileToAuthStore(profile: UserProfileDto): void {
  useAuthStore.getState().updateUser({
    fullName: profile.fullName,
    username: profile.username ?? undefined,
    phoneNumber: profile.phoneNumber ?? undefined,
    avatarUrl: profile.avatarUrl ?? null,
    roles: profile.roles.length > 0 ? profile.roles : undefined,
  });
}

export function useMyProfile(enabled = true) {
  return useQuery({
    queryKey: USER_PROFILE_QUERY_KEYS.me,
    queryFn: () => userProfileService.getMyProfile(),
    enabled,
  });
}

export function useUpdateMyProfile() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: (payload: UpdateProfileRequest) =>
      userProfileService.updateMyProfile(payload),
    onSuccess: (updated) => {
      queryClient.setQueryData(USER_PROFILE_QUERY_KEYS.me, updated);
      syncProfileToAuthStore(updated);
    },
  });
}

export function useUploadMyAvatar() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: (file: File) => userProfileService.uploadMyAvatar(file),
    onSuccess: (updated) => {
      queryClient.setQueryData(USER_PROFILE_QUERY_KEYS.me, updated);
      syncProfileToAuthStore(updated);
    },
  });
}

export function useRemoveMyAvatar() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: () => userProfileService.removeMyAvatar(),
    onSuccess: (updated) => {
      queryClient.setQueryData(USER_PROFILE_QUERY_KEYS.me, updated);
      syncProfileToAuthStore(updated);
    },
  });
}

export function useChangePassword() {
  return useMutation({
    mutationFn: (payload: ChangePasswordRequest) =>
      authService.changePassword({
        currentPassword: payload.currentPassword,
        newPassword: payload.newPassword,
      }),
    onSuccess: (authData) => {
      useAuthStore.getState().setAuth(authData);
    },
  });
}
