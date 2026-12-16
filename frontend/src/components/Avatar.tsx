import { useQuery } from '@tanstack/react-query'
import { useEffect, useState, type ReactNode } from 'react'
import { backendMode, http } from '../services/http'
import { cn } from './ui'

/** Fetches a private profile picture through the authenticated API and exposes it as an object URL. */
export function useAvatarUrl(userId?: string, hasAvatar?: boolean, version?: string | null) {
  const enabled = Boolean(backendMode && userId && hasAvatar && version)
  const { data } = useQuery({
    queryKey: ['avatar', userId, version], enabled, staleTime: Infinity, gcTime: 0,
    queryFn: () => http.avatar(userId!, version!),
  })
  const [image, setImage] = useState<{ blob: Blob; url: string }>()
  useEffect(() => {
    if (!enabled || !data) { setImage(undefined); return }
    const url = URL.createObjectURL(data)
    setImage({ blob: data, url })
    return () => URL.revokeObjectURL(url)
  }, [enabled, data])
  return enabled && image && image.blob === data ? image.url : undefined
}

export function ProfileAvatar({ userId, name, hasAvatar, version, fallback, className, alt, ...rest }: {
  userId?: string; name?: string; hasAvatar?: boolean; version?: string | null; fallback?: ReactNode; className?: string; alt?: string
  'aria-hidden'?: boolean
}) {
  const url = useAvatarUrl(userId, hasAvatar, version)
  const [failed, setFailed] = useState<string>()
  const initials = (name ?? '').trim().split(/\s+/).slice(0, 2).map((part) => part.charAt(0).toUpperCase()).join('')
  return <span className={cn('avatar', className)} {...rest}>
    {url && failed !== url ? <img className="avatar-image" src={url} alt={alt ?? ''} onError={() => setFailed(url)} /> : fallback ?? (initials || '?')}
  </span>
}
