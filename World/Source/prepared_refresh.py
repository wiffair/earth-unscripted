"""Serve verified prepared bytes; revalidate sources off the driving path.

Storage policy only: deliberately outside the numeric generator identity.
One numeric executor owns all builder state. Refresh proposals never replace
an area already delivered in this session, and required jobs preempt refresh.
"""
from pathlib import Path
from concurrent.futures import Future, ThreadPoolExecutor
import hashlib, itertools, json, queue, shutil, threading, time, uuid


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def atomic(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    part = path.with_name(path.name + '.' + uuid.uuid4().hex + '.partial')
    part.write_text(json.dumps(value, separators=(',', ':')))
    part.replace(path)


class RefreshDeferred(BaseException):
    pass


class PreparationExecutor:
    """Required jobs precede speculative refresh; no concurrent builders."""
    def __init__(self):
        self.queue = queue.PriorityQueue()
        self.sequence = itertools.count()
        self.lock = threading.Lock()
        self.preempt = threading.Event()
        self.background = False
        self.closed = False
        self.thread = threading.Thread(target=self._run, daemon=True)
        self.thread.start()

    def submit(self, action, *args):
        return self._submit(False, action, args)

    def submit_background(self, action, *args):
        return self._submit(True, action, args)

    def _submit(self, background, action, args):
        with self.lock:
            if self.closed:
                raise RuntimeError('Preparation executor closed')
            if not background and self.background:
                self.preempt.set()
            future = Future()
            self.queue.put((int(background), next(self.sequence), future, action, args))
            return future

    def check_refresh(self):
        if self.preempt.is_set() or self.closed:
            raise RefreshDeferred('Required work takes priority')

    def _run(self):
        while True:
            priority, _, future, action, args = self.queue.get()
            if action is None:
                return
            with self.lock:
                self.background = bool(priority)
                self.preempt.clear()
                # A required job may have arrived immediately before selection.
                with self.queue.mutex:
                    if priority and self.queue.queue and self.queue.queue[0][0] == 0:
                        self.preempt.set()
            if not future.set_running_or_notify_cancel():
                with self.lock:
                    self.background = False
                continue
            try:
                future.set_result(action(*args))
            except BaseException as error:
                future.set_exception(error)
            finally:
                with self.lock:
                    self.background = False

    def shutdown(self, wait=False, cancel_futures=True):
        with self.lock:
            self.closed = True
            self.preempt.set()
            if cancel_futures:
                while True:
                    try:
                        _, _, future, _, _ = self.queue.get_nowait()
                        future.cancel()
                    except queue.Empty:
                        break
            self.queue.put((-1, next(self.sequence), None, None, ()))
        if wait:
            self.thread.join()


class PreparedRefreshMixin:
    def _frame_compatible(self, model, manifest):
        """Names are presentation; every numeric frame/recipe field must match."""
        from region_frame import RegionFrame
        import area_pipeline
        saved = model.get('frame')
        if not isinstance(saved, dict):
            return False
        current = self.frame.identity()
        if {k:v for k,v in saved.items() if k!='name'} != {k:v for k,v in current.items() if k!='name'}:
            return False
        if manifest['generator'] in self.compatible:
            return True
        # Recompute the old display-name recipe with TODAY'S actual installed
        # numeric code. An earlier numeric implementation cannot pass this
        # check, even when its projection and coordinates happen to match.
        legacy_frame = RegionFrame(**saved)
        if not isinstance(legacy_frame.name, str) or len(legacy_frame.name)>160:
            return False
        if hasattr(self, 'os_buildings'):
            modes = [self.os_buildings]
            if not self.os_buildings and manifest.get('osOpenMapBuildingSource',{}).get('status') in ('os-selected','os-covered-empty'):
                modes.append(True)
            expected = {area_pipeline.generator_identity(legacy_frame,os_buildings=mode) for mode in modes}
        else:
            expected = {area_pipeline.generator_identity(legacy_frame)}
        if manifest['generator'] not in expected:
            return False
        self.compatible.add(manifest['generator'])
        return True

    def _adopt_frame_alias(self, tile):
        """Reuse byte-identical legacy prepared data across route labels."""
        name = f'{tile[0]}_{tile[1]}'
        target = self.prepared/(name+'.json')
        if target.exists() and (self.prepared/(name+'.manifest.json')).exists():
            return
        root = self.cache/'Prepared'/self.frame.identifier
        folders = sorted((p for p in root.iterdir() if p.is_dir() and not p.is_symlink()),key=lambda p:p.stat().st_mtime,reverse=True)[:32]
        for folder in folders:
            if folder==self.prepared:
                continue
            receipt, output = folder/(name+'.manifest.json'), folder/(name+'.json')
            try:
                if output.is_symlink() or receipt.is_symlink():
                    continue
                manifest = json.loads(receipt.read_text())
                if manifest['file']!=name+'.json' or tuple(manifest['tile'])!=tuple(tile) or manifest['format']!=__import__('area_pipeline').CACHE_FORMAT or output.stat().st_size!=manifest['bytes'] or digest(output)!=manifest['sha256']:
                    continue
                model=json.loads(output.read_text())
                if (model['tileX'],model['tileZ'])!=tuple(tile) or not self._frame_compatible(model,manifest):
                    continue
                from area_pipeline import check_seams,core_bounds
                if self.protected_tiles is not None:
                    check_seams(model,self._neighbour_models(core_bounds(tile),self.protected_tiles))
                part=target.with_suffix('.json.frame-alias.partial')
                shutil.copyfile(output,part);part.replace(target)
                atomic(self.prepared/receipt.name,manifest)
                self.event('prepared-frame-label-reused',tile=name,sha256=manifest['sha256'],cachedGenerator=manifest['generator'],requestedGenerator=self.version)
                return
            except (OSError,ValueError,KeyError,TypeError):
                continue

    def _prepare_locked(self, tile):
        from area_pipeline import check_seams, CACHE_FORMAT
        policy = getattr(self, 'refresh_policy', None)
        if policy:
            policy.adopt(tile)
        self._adopt_frame_alias(tile)
        # Keep generator/hash/seam checks. Age is a refresh trigger, not an
        # integrity failure. The fallback path still rebuilds invalid data.
        folders = [self.prepared]
        full = getattr(self, 'full_detail_prepared', self.prepared)
        if not getattr(self, 'os_buildings', True) and full != self.prepared:
            folders.insert(0, full)
        name = f'{tile[0]}_{tile[1]}'
        for folder in folders:
            output, receipt = folder / (name + '.json'), folder / (name + '.manifest.json')
            try:
                if output.is_symlink() or receipt.is_symlink():
                    continue
                manifest = json.loads(receipt.read_text())
                if manifest['format'] != CACHE_FORMAT or manifest['file'] != name+'.json' or tuple(manifest['tile']) != tuple(tile) or output.stat().st_size != manifest['bytes'] or digest(output) != manifest['sha256']:
                    continue
                if folder != self.prepared and manifest.get('osOpenMapBuildingSource', {}).get('status') not in ('os-selected', 'os-covered-empty'):
                    continue
                model = json.loads(output.read_text())
                if (model['tileX'], model['tileZ']) != tuple(tile) or not self._frame_compatible(model,manifest):
                    continue
                if self.protected_tiles is not None:
                    check_seams(model, self._neighbour_models(__import__('area_pipeline').core_bounds(tile), self.protected_tiles))
                if folder != self.prepared:
                    target = self.prepared / (name + '.json')
                    part = target.with_suffix('.json.partial')
                    shutil.copyfile(output, part)
                    part.replace(target)
                    manifest = dict(manifest, file=target.name)
                    atomic(self.prepared / receipt.name, manifest)
                output.touch()
                self.event('prepared-cache-hit', tile=name, sha256=manifest['sha256'], staleWhileRevalidate=True)
                if policy:
                    policy.schedule(tile, manifest)
                return model, manifest, True
            except (OSError, ValueError, KeyError, TypeError):
                continue
        return super()._prepare_locked(tile)


class RefreshPolicy:
    def __init__(self, pipeline, executor, factory, event, clear_context=lambda: None):
        self.pipeline, self.executor, self.factory, self.event = pipeline, executor, factory, event
        self.clear_context = clear_context
        self.root = pipeline.cache / 'PreparedRefresh' / pipeline.frame.identifier / pipeline.version[:16]
        self.root.mkdir(parents=True, exist_ok=True)
        self.metadata = ThreadPoolExecutor(max_workers=1, thread_name_prefix='source-revalidation')
        self.lock = threading.Lock()
        self.active = set()
        self.closed = False

    def paths(self, tile):
        directory = self.root / f'{tile[0]}_{tile[1]}'
        return directory, directory / 'validation.json', directory / 'proposal.json'

    def schedule(self, tile, manifest):
        import os_openmap_buildings, international_buildings
        from area_pipeline import OSM_MAX_AGE_SECONDS
        tile = tuple(tile)
        now = time.time()
        due = now - manifest['createdUTC'] >= OSM_MAX_AGE_SECONDS or os_openmap_buildings.retry_due(manifest) or international_buildings.retry_due(manifest)
        if not due:
            return
        _, validation, proposal = self.paths(tile)
        try:
            saved = json.loads(validation.read_text())
            if saved['sha256'] == manifest['sha256'] and now < saved['nextCheckUTC']:
                return
        except (OSError, ValueError, KeyError, TypeError):
            pass
        with self.lock:
            if self.closed or tile in self.active or len(self.active) >= 8 or proposal.exists() or len(list(self.root.glob('*/proposal.json'))) >= 8:
                return
            self.active.add(tile)
        self.event('prepared-refresh-queued', tile=list(tile))
        try:
            self.metadata.submit(self._check, tile, dict(manifest))
        except RuntimeError:
            with self.lock:
                self.active.discard(tile)

    def _check(self, tile, manifest):
        _, validation, _ = self.paths(tile)
        delegated = False
        try:
            unchanged = self.sources_unchanged(manifest)
            if self.closed:
                return
            if unchanged:
                atomic(validation, dict(sha256=manifest['sha256'], nextCheckUTC=time.time()+86400, result='source-unchanged'))
                self.event('prepared-refresh-unchanged', tile=list(tile))
                return
            self.executor.submit_background(self._refresh, tile, manifest)
            delegated = True
        except Exception as error:
            atomic(validation, dict(sha256=manifest['sha256'], nextCheckUTC=time.time()+300, result='retry', error=str(error)))
            self.event('prepared-refresh-retry', tile=list(tile), error=str(error))
        finally:
            if not delegated:
                with self.lock:
                    self.active.discard(tile)

    def sources_unchanged(self, manifest):
        """A fixed OS release needs no geometry rebuild after revalidation."""
        import os_openmap_buildings as osb
        from area_pipeline import OSM_MAX_AGE_SECONDS
        status = manifest.get('osOpenMapBuildingSource', {})
        if time.time()-manifest['createdUTC'] >= OSM_MAX_AGE_SECONDS or manifest.get('internationalBuildingSource') or status.get('status') not in ('os-selected', 'os-covered-empty') or status.get('fallback'):
            return False
        root = self.pipeline.raw / 'OSOpenMapLocal'
        product = osb._json_cache(root, 'product.json', osb.PRODUCT)
        downloads = osb._json_cache(root, 'downloads.json', osb.PRODUCT + '/downloads')
        # _json_cache can retain last-known metadata on network failure. Do
        # not mistake that useful offline fallback for a fresh validation.
        if any(time.time()-(root / name).stat().st_mtime > osb.METADATA_TTL for name in ['product.json', 'downloads.json']):
            raise ValueError('Fresh source metadata unavailable; retained area remains usable')
        if product.get('version') != status.get('release'):
            return False
        old = {r['area']: r for r in manifest.get('sourceReceipts', []) if r.get('provider') == 'OS OpenMap Local'}
        for square in status.get('coverageSquares', []):
            rows = [r for r in downloads if r.get('area') == square and r.get('format') == 'ESRI® Shapefile']
            if len(rows) != 1 or square not in old or rows[0].get('md5') != old[square].get('officialMD5'):
                return False
        return True

    def _refresh(self, tile, manifest):
        directory, validation, proposal = self.paths(tile)
        self.clear_context()
        def event(kind, **fields):
            self.executor.check_refresh()
            self.event(kind, backgroundRefresh=True, **fields)
        import profile_solver
        try:
            self.executor.check_refresh()
            fresh = self.factory(event)
            fresh.prepared = directory / 'Prepared'
            fresh.work = directory / 'Work'
            fresh.prepared.mkdir(parents=True, exist_ok=True)
            fresh.work.mkdir(parents=True, exist_ok=True)
            fresh.protected_tiles = set(self.pipeline.protected_tiles or ())
            fresh._neighbour_models = self.pipeline._neighbour_models
            # Refresh cannot evict a delivered area's source or prepared bytes.
            fresh.prune = lambda: None
            profile_solver.configure(self.executor.check_refresh, lambda seconds: self.executor.check_refresh())
            model, candidate, _ = fresh.prepare(tile)
            self.executor.check_refresh()
            # A provider outage must not turn a successful last-known source
            # into a lower-detail replacement merely because a retry ran.
            for key in ['osOpenMapBuildingSource', 'internationalBuildingSource']:
                old, new = manifest.get(key, {}), candidate.get(key, {})
                if old and old.get('status') != 'fallback' and not old.get('fallback'):
                    if not new or new.get('status') == 'fallback' or new.get('fallback'):
                        raise ValueError('Retaining better cached source detail after refresh fallback')
            atomic(proposal, dict(baseSha256=manifest['sha256'], manifest=candidate))
            self.event('prepared-refresh-staged', tile=list(tile), sha256=candidate['sha256'])
        except RefreshDeferred:
            atomic(validation, dict(sha256=manifest['sha256'], nextCheckUTC=time.time()+30, result='deferred-for-required-work'))
            self.event('prepared-refresh-deferred', tile=list(tile))
        except Exception as error:
            atomic(validation, dict(sha256=manifest['sha256'], nextCheckUTC=time.time()+300, result='retry', error=str(error)))
            self.event('prepared-refresh-retry', tile=list(tile), error=str(error))
        finally:
            profile_solver.configure()
            with self.lock:
                self.active.discard(tile)

    def adopt(self, tile):
        # Current-session roads/colliders and outstanding downloads stay stable.
        if tile in (self.pipeline.protected_tiles or ()):
            return
        from area_pipeline import check_seams, core_bounds, CACHE_FORMAT
        directory, _, proposal = self.paths(tile)
        if not proposal.exists():
            return
        name = f'{tile[0]}_{tile[1]}'
        try:
            saved = json.loads(proposal.read_text())
            candidate = saved['manifest']
            output = directory / 'Prepared' / (name + '.json')
            old = json.loads((self.pipeline.prepared / (name + '.manifest.json')).read_text())
            if old['sha256'] != saved['baseSha256'] or candidate['generator'] not in self.pipeline.compatible or candidate['format'] != CACHE_FORMAT or candidate['file'] != name+'.json' or tuple(candidate['tile']) != tuple(tile) or output.stat().st_size != candidate['bytes'] or digest(output) != candidate['sha256']:
                raise ValueError('Refresh proposal no longer matches its base')
            model = json.loads(output.read_text())
            if (model['tileX'], model['tileZ']) != tuple(tile):
                raise ValueError('Refresh tile mismatch')
            check_seams(model, self.pipeline._neighbour_models(core_bounds(tile), self.pipeline.protected_tiles))
            target = self.pipeline.prepared / (name + '.json')
            part = target.with_suffix('.json.refresh.partial')
            shutil.copyfile(output, part)
            part.replace(target)
            atomic(self.pipeline.prepared / (name + '.manifest.json'), candidate)
            proposal.unlink()
            shutil.rmtree(directory)
            self.event('prepared-refresh-adopted', tile=list(tile), sha256=candidate['sha256'])
        except (OSError, ValueError, KeyError, TypeError) as error:
            self.event('prepared-refresh-declined', tile=list(tile), error=str(error))
            proposal.unlink(missing_ok=True)

    def close(self):
        with self.lock:
            self.closed = True
        self.metadata.shutdown(wait=False, cancel_futures=True)
