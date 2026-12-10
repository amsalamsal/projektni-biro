# frozen_string_literal: true

module ProjektniBiro
  module SiteDesignPro
    module Builders
      # Surface slab: top at boundary elevation + topOffset, extruded down by thickness.
      class Slab < PolygonBuilder
        def build(e, c)
          return build_draped(e, c) if draped?(e)

          outer, holes = polygon_rings(e)
          top = base_z(outer) + e.num('topOffset')
          c.mesh(Mesh.prism(outer, top - e.num('thickness', 0.08), top, holes), material: mat(e, 'material'), name: 'Površina')
        end

        private

        # Road surfaces with elevation marks come as faces following the road profile ("x,y,z;x,y,z;x,y,z|..."):
        # triangles where the surface bends, one polygon for each flat or evenly sloped part.
        def draped?(e)
          t = e.custom['triangles']
          t.is_a?(String) && !t.empty?
        end

        def build_draped(e, c)
          top = e.num('topOffset')
          polys = e.custom['triangles'].split('|').map do |tri|
            tri.split(';').map do |p|
              x, y, z = p.split(',').map(&:to_f)
              [x, y, z + top]
            end
          end
          polys.select! { |t| t.length >= 3 }
          return if polys.empty?

          # triangles of one curved or sloped surface: the edges between them are softened, corners stay sharp
          thickness = e.custom['openSurface'] == true ? 0.0 : e.num('thickness', 0.0)
          polys = Slab.closed_body(polys, thickness) if thickness > 0.001
          c.mesh(polys, material: mat(e, 'material'), name: 'Površina', smooth: true, solid: false)
        end

        public

        # A closed body from the top faces of a surface (triangles or polygons): the top (facing up), the bottom the
        # thickness lower (facing down) and vertical sides along the outline (edges used by one face only), facing
        # out. So a kerb or sidewalk on a sloped street has its sides like a flat one.
        def self.closed_body(tris, thickness)
          key = ->(p) { [(p[0] * 1e4).round, (p[1] * 1e4).round] }
          up = tris.map do |t|
            n = 0.0
            t.each_with_index { |p, i| q = t[(i + 1) % t.length]; n += (p[0] * q[1]) - (q[0] * p[1]) }
            n.negative? ? t.reverse : t
          end
          count = Hash.new(0)
          up.each { |t| t.length.times { |i| count[[key.call(t[i]), key.call(t[(i + 1) % t.length])].sort] += 1 } }
          down = ->(p) { [p[0], p[1], p[2] - thickness] }
          out = up.dup
          up.each do |t|
            out << t.reverse.map { |p| down.call(p) }
            t.length.times do |i|
              a = t[i]
              b = t[(i + 1) % t.length]
              next unless count[[key.call(a), key.call(b)].sort] == 1

              # a -> b runs counter-clockwise around the top, so the outside is on its right
              out << [a, down.call(a), down.call(b), b]
            end
          end
          out
        end
      end
      register('slab', Slab)

      # Traffic island (splitter island of a roundabout arm): a kerb all round, its rounded ends as smooth as in the
      # drawing, filled with grass a little below the top of the kerb.
      class TrafficIsland < PolygonBuilder
        def build(e, c)
          g = e.geometry
          outer = Geometry.dedupe(Geometry.tessellate(g[:outer][:vertices], g[:outer][:bulges], true, 0.002, 256), true)
          return if outer.length < 3

          top = base_z(outer) + e.num('topOffset', 0.15)
          bottom = top - e.num('thickness', 0.3)
          kerb = e.num('kerbWidth', 0.12)
          inner = kerb.positive? ? Geometry.offset_ring(outer, -kerb) : nil
          if inner
            c.mesh(Mesh.prism(outer, bottom, top, [inner]), material: mat(e, 'material', 'concrete'), name: 'Ivičnjak otoka')
            c.mesh(Mesh.prism(inner, bottom, top - e.num('grassBelow', 0.03)), material: mat(e, 'grassMaterial', 'grass'), name: 'Trava')
          else
            c.mesh(Mesh.prism(outer, bottom, top), material: mat(e, 'material', 'concrete'), name: 'Otok')
          end
        end
      end
      register('traffic_island', TrafficIsland)

      # Building / reference massing.
      class Massing < PolygonBuilder
        def build(e, c)
          outer, holes = polygon_rings(e)
          z0 = base_z(outer) + e.num('baseOffset')
          c.mesh(Mesh.prism(outer, z0, z0 + e.num('height', 12.0), holes), material: mat(e, 'material', 'building_massing'), name: 'Volumen')
        end
      end
      register('massing', Massing)

      # Translucent zone volume.
      class Zone < PolygonBuilder
        def build(e, c)
          outer, holes = polygon_rings(e)
          z0 = base_z(outer) + e.num('baseOffset')
          c.mesh(Mesh.prism(outer, z0, z0 + e.num('height', 2.0), holes), material: mat(e, 'material', 'zone_generic'), name: 'Zona')
        end
      end
      register('zone', Zone)

      # Reference outline: edges only.
      class Outline < PolygonBuilder
        def build(e, c)
          outer, holes = polygon_rings(e)
          dz = e.num('lineHeight', 0.02)
          lift = ->(r) { r.map { |p| [p[0], p[1], (p[2] || 0.0) + dz] } }
          c.edges(lift.call(outer), closed: true, name: 'Kontura')
          holes.each { |h| c.edges(lift.call(h), closed: true, name: 'Kontura otvora') }
        end
      end
      register('outline', Outline)

      # Planting bed: soil layer plus a simplified planting mass (or individual clumps at presentation LOD).
      class PlantingArea < PolygonBuilder
        MAX_CLUMPS = 2000

        def build(e, c)
          outer, holes = polygon_rings(e)
          top = base_z(outer) + e.num('topOffset')
          c.mesh(Mesh.prism(outer, top - e.num('soilThickness', 0.3), top, holes), material: mat(e, 'soilMaterial', 'soil'), name: 'Zemlja')
          h = e.num('plantHeight')
          return if h <= 0

          spacing = e.param('plantSpacing')
          if @ctx.presentation? && spacing.is_a?(Numeric) && spacing.positive?
            build_clumps(e, c, outer, holes, top, h, spacing.to_f)
          else
            inset = Geometry.offset_ring(outer, -0.05) || outer
            c.mesh(Mesh.prism(inset, top, top + h, holes), material: mat(e, 'plantMaterial', 'planting_mixed'), name: 'Zasad')
          end
        end

        private

        def build_clumps(e, c, outer, holes, top, h, spacing)
          xs = outer.map { |p| p[0] }
          ys = outer.map { |p| p[1] }
          count = 0
          material = mat(e, 'plantMaterial', 'planting_mixed')
          key = "clump|#{fmt(spacing)}|#{fmt(h)}|#{material}|#{@ctx.lod}"
          y = ys.min + (spacing / 2)
          row = 0
          while y < ys.max
            x = xs.min + (spacing / 2) + (row.odd? ? spacing / 2 : 0)
            while x < xs.max
              pt = [x, y]
              if Geometry.point_in_polygon?(pt, outer) && holes.none? { |hole| Geometry.point_in_polygon?(pt, hole) }
                count += 1
                if count > MAX_CLUMPS
                  warn(e, 'SDP-B010', "Broj grupa biljaka ograničen je na #{MAX_CLUMPS}; ostatak gredice prikazan je kao masa.")
                  return
                end
                c.instance(key, [x, y, top], (x * 7.3) % (2 * Math::PI), name: 'Biljka') do |dc|
                  dc.mesh(Mesh.ellipsoid([0, 0, h / 2], spacing * 0.45, spacing * 0.45, h / 2, 8, 4), material: material, name: 'Biljka', smooth: true)
                end
              end
              x += spacing
            end
            y += spacing * 0.866
            row += 1
          end
        end
      end
      register('planting_area', PlantingArea)

      # Raised planter: perimeter wall, soil and optional planting.
      class Planter < PolygonBuilder
        def build(e, c)
          outer, = polygon_rings(e)
          z0 = base_z(outer)
          h = e.num('height', 0.6)
          inner = Geometry.offset_ring(outer, -e.num('wallThickness', 0.1))
          unless inner
            warn(e, 'SDP-B001', 'Žardinjera je preuska za debljinu zida; izrađena je kao puni blok.', 'Smanjite debljinu zida ili povećajte žardinjeru.')
            c.mesh(Mesh.prism(outer, z0, z0 + h), material: mat(e, 'material', 'concrete'), name: 'Žardinjera')
            return
          end
          c.mesh(Mesh.prism(outer, z0, z0 + h, [inner]), material: mat(e, 'material', 'concrete'), name: 'Zid žardinjere')
          soil_top = z0 + h - e.num('soilDepthBelowTop', 0.05)
          c.mesh(Mesh.prism(inner, z0, soil_top), material: mat(e, 'soilMaterial', 'soil'), name: 'Zemlja')
          ph = e.num('plantHeight')
          return if ph <= 0

          plants = Geometry.offset_ring(inner, -0.05) || inner
          c.mesh(Mesh.prism(plants, soil_top, soil_top + ph), material: mat(e, 'plantMaterial', 'planting_mixed'), name: 'Zasad')
        end
      end
      register('planter', Planter)

      # Flight of steps on the oriented rectangle of the boundary, ascending away from the first edge.
      class Steps < PolygonBuilder
        def build(e, c)
          outer, = polygon_rings(e)
          r = Geometry.oriented_rect(outer)
          rise = e.num('totalRise', 0.6)
          n = [(rise / e.num('riserHeight', 0.15) - 1e-9).ceil, 1].max
          riser = rise / n
          going = r[:length_v] / n
          profile = [[0.0, 0.0]]
          n.times do |k|
            profile << [k * going, (k + 1) * riser]
            profile << [(k + 1) * going, (k + 1) * riser]
          end
          profile << [r[:length_v], 0.0]
          origin = [r[:origin][0], r[:origin][1], r[:z]]
          c.mesh(Mesh.extrude_profile(origin, r[:u], r[:v], profile, r[:length_u]), material: mat(e, 'material', 'concrete'), name: "Stepenice (#{n} stepenika)")
        end
      end
      register('steps', Steps)

      # Ramp slab rising from the first boundary edge to the opposite side.
      class Ramp < PolygonBuilder
        def build(e, c)
          outer, = polygon_rings(e)
          r = Geometry.oriented_rect(outer)
          rise = e.num('rise', 0.3)
          t = e.num('thickness', 0.2)
          profile = [[0.0, -t], [r[:length_v], rise - t], [r[:length_v], rise], [0.0, 0.0]]
          origin = [r[:origin][0], r[:origin][1], r[:z]]
          c.mesh(Mesh.extrude_profile(origin, r[:u], r[:v], profile, r[:length_u]), material: mat(e, 'material', 'concrete'), name: 'Rampa')
        end
      end
      register('ramp', Ramp)
    end
  end
end
