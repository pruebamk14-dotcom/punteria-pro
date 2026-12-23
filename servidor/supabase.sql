-- Puntería Pro: ranking en línea. Pégalo entero en SQL Editor y pulsa Run. Se puede ejecutar más de una vez.
-- Nadie lee ni escribe la tabla directamente: solo existen las cuatro funciones de abajo.
-- Cada programa guarda una clave secreta propia. Aquí solo queda su huella, así que nadie puede cambiar los datos de otro.

create table if not exists public.jugadores (
  huella     bytea primary key,
  apodo      text not null check (apodo ~ '^[A-Za-z0-9_.-]{3,16}$'),
  puntos     int  not null check (puntos between 0 and 1000),
  rondas     int  not null check (rondas between 10 and 100000),
  bajas      int  not null check (bajas between 0 and rondas * 5),
  muertes    int  not null check (muertes between 0 and rondas),
  cabezas    int  not null check (cabezas between 0 and bajas),
  semana     date not null,
  sem_puntos int  not null check (sem_puntos between 0 and 1000),
  sem_rondas int  not null check (sem_rondas between 0 and rondas),
  visto      timestamptz not null default now()
);
create unique index if not exists jugadores_apodo on public.jugadores (lower(apodo));
alter table public.jugadores enable row level security;
revoke all on public.jugadores from public, anon, authenticated;

-- Entrar en el ranking o actualizar los datos propios.
create or replace function public.pp_subir(clave text, apodo text, puntos int, rondas int, bajas int, muertes int, cabezas int, sem_puntos int, sem_rondas int)
returns void language plpgsql security definer set search_path = '' as $$
declare h bytea;
begin
  if clave is null or clave !~ '^[0-9a-f]{64}$' then raise exception 'clave no válida'; end if;
  h := sha256(convert_to(clave, 'UTF8'));
  if not exists (select 1 from public.jugadores j where j.huella = h) and (select count(*) from public.jugadores) >= 1000 then
    raise exception 'ranking lleno';
  end if;
  insert into public.jugadores as j values (h, pp_subir.apodo, pp_subir.puntos, pp_subir.rondas, pp_subir.bajas, pp_subir.muertes, pp_subir.cabezas,
    date_trunc('week', now() at time zone 'utc')::date, pp_subir.sem_puntos, pp_subir.sem_rondas, now())
  on conflict (huella) do update set apodo = excluded.apodo, puntos = excluded.puntos, rondas = excluded.rondas, bajas = excluded.bajas, muertes = excluded.muertes,
    cabezas = excluded.cabezas, semana = excluded.semana, sem_puntos = excluded.sem_puntos, sem_rondas = excluded.sem_rondas, visto = now();
exception when unique_violation then raise exception 'apodo ocupado';
end $$;

-- Avisar de que el programa sigue abierto.
create or replace function public.pp_aqui(clave text)
returns void language sql security definer set search_path = '' as $$
  update public.jugadores j set visto = now() where j.huella = sha256(convert_to(clave, 'UTF8'));
$$;

-- Salir y borrar los datos propios.
create or replace function public.pp_salir(clave text)
returns void language sql security definer set search_path = '' as $$
  delete from public.jugadores j where j.huella = sha256(convert_to(clave, 'UTF8'));
$$;

-- Ver el ranking. No devuelve claves, huellas ni la hora exacta de conexión.
create or replace function public.pp_ranking(clave text default null)
returns table (apodo text, puntos int, rondas int, bajas int, muertes int, cabezas int, sem_puntos int, sem_rondas int, conectado boolean, yo boolean)
language sql stable security definer set search_path = '' as $$
  select j.apodo, j.puntos, j.rondas, j.bajas, j.muertes, j.cabezas,
    case when j.semana = date_trunc('week', now() at time zone 'utc')::date then j.sem_puntos else 0 end,
    case when j.semana = date_trunc('week', now() at time zone 'utc')::date then j.sem_rondas else 0 end,
    j.visto > now() - interval '3 minutes',
    coalesce(j.huella = sha256(convert_to(clave, 'UTF8')), false)
  from public.jugadores j order by j.puntos desc, j.rondas desc limit 100;
$$;

revoke all on function public.pp_subir(text, text, int, int, int, int, int, int, int), public.pp_aqui(text), public.pp_salir(text), public.pp_ranking(text) from public;
grant execute on function public.pp_subir(text, text, int, int, int, int, int, int, int), public.pp_aqui(text), public.pp_salir(text), public.pp_ranking(text) to anon, authenticated;
notify pgrst, 'reload schema';

-- Comprobación: abajo tiene que salir una fila que dice LISTO.
select case when count(*) = 4 then 'LISTO' else 'FALTA ALGO' end as resultado, count(*) as funciones
from pg_proc p join pg_namespace n on n.oid = p.pronamespace
where n.nspname = 'public' and p.proname in ('pp_subir', 'pp_aqui', 'pp_salir', 'pp_ranking');
